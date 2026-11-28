# MCP File Inspector

Servidor local de lectura por stdio para una única sesión de revisión. No abre un puerto HTTP. La aplicación que lo inicia administra los repositorios y entrega su alcance antes del arranque; el modelo no dispone de herramientas para modificarlo.

## Alcance de esta fase

Implementado:

- Contexto inmutable recibido mediante un archivo de sesión del host.
- Repositorios fuera de appsettings.json.
- Filtros de lectura aplicados también a solicitudes directas, no solo a listados.
- Validación de límites de directorio, rutas absolutas, streams alternativos y enlaces que escapen de la raíz autorizada.
- Cancelación, límite de llamadas, plazo por sesión y presupuesto de contenido UTF-8.
- Contenido literal con sangría, rangos inclusivos de líneas y SHA-256 del contenido devuelto.
- Metadatos explícitos cuando una lectura, listado o búsqueda es parcial.
- Resumen de consultas y consumo ligado al identificador de revisión.
- Lectura de archivos, listados, búsquedas y diffs desde los commits base/target fijados por el host.
- Instrucciones privadas generales, C#, VB.NET y SQL desde Storage, con conexión obtenida de Key Vault.
- Contenido de instrucciones fijado durante la sesión, con hash SHA-256, ETag, fecha y VersionId cuando Storage lo habilita.

Para evidencias de la revisión se deben usar las herramientas Git. Reciben únicamente `version=base|target`; el agente no puede indicar otro SHA o rama. No cambian HEAD, índice ni archivos. La raíz debe ser la raíz real de un repositorio Git con ambos commits disponibles; no se admiten carpetas internas como repositorios ni repositorios bare.

Las herramientas originales siguen consultando el **directorio de trabajo** y lo indican en su descripción. Su contenido no debe presentarse como evidencia del target. La siguiente fase conectará el cliente MCP por stdio con los agentes de CodeReviewApp y precargará las instrucciones obligatorias antes de cada análisis.

## Datos entregados por el host

El host prepara los repositorios y crea un JSON temporal de sesión, fuera de las carpetas expuestas. Ejemplo:

```json
{
  "reviewRequestId": "11111111-1111-4111-8111-111111111111",
  "repositories": [
    {
      "repositoryId": "22222222-2222-4222-8222-222222222222",
      "name": "RepositoryAlias",
      "localPath": "C:/path/to/prepared/repository",
      "baseCommit": "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
      "targetCommit": "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb"
    }
  ]
}
```

El ejemplo completo está en ../Templates/review-session.example.json. Sustituya ruta, identificadores y SHA por valores reales. Las rutas deben ser absolutas y existir; los SHA deben ser completos de 40 o 64 caracteres hexadecimales. Esta fase valida su formato, no su existencia en Git.

La definición se copia a memoria una sola vez. Cambiar después el JSON no cambia el proceso ya iniciado. Para otra revisión, el host crea otra sesión y otro proceso, evitando mezclar equipos, repositorios o presupuestos.

## Configuración estable del servidor

appsettings.json conserva:

- AllowedExtensions.
- ExcludedDirectories.
- ExcludedExtensions: incluye sufijos compuestos como .min.js.
- ExcludedFiles: nombres y patrones como *.generated.cs.
- CodeContextOptions: límites de llamadas, segundos, bytes de contenido, tamaño por lectura y cantidad de archivos a listar.

No contiene AllowedRoots ni nombres/rutas de repositorios. Los límites deben ser positivos y los filtros se comparan sin distinguir mayúsculas. appsettings.json se carga junto al ejecutable, independientemente del directorio de trabajo del cliente.

MaxSeconds comienza con la primera consulta de archivos. MaxBytes contabiliza el contenido UTF-8 procesado para devolver lecturas, listar rutas o buscar dentro de archivos. Una lectura por líneas no entrega el resto del archivo; permite consultar rangos tardíos en archivos grandes. La búsqueda está acotada por tamaño por archivo y puede indicar cobertura parcial.

MaxDegreeOfParallelism se conserva como opción de compatibilidad; las búsquedas actuales recorren los archivos secuencialmente para controlar el consumo de la sesión.

## Arranque

```powershell
dotnet build McpFileInspector/McpFileInspector.csproj -r win-x64 --self-contained false
dotnet McpFileInspector/bin/Debug/net10.0/win-x64/McpFileInspector.dll --session-file C:/runtime/review-session.json
```

También se admite MCP_REVIEW_SESSION_FILE como variable de entorno. Si falta el archivo o el contexto es inválido, el servidor no arranca. El host elimina su archivo temporal cuando termina la sesión.

Los mensajes de diagnóstico van a stderr; stdout queda reservado al protocolo MCP.

Ejemplo de cliente C#:

```csharp
var transport = new StdioClientTransport(new StdioClientTransportOptions
{
    Command = "dotnet",
    Arguments = [serverDllPath, "--session-file", sessionFilePath]
});

await using var client = await McpClient.CreateAsync(
    transport, cancellationToken: cancellationToken);

var tools = await client.ListToolsAsync(
    cancellationToken: cancellationToken);
```

El ejecutable puede mantenerse como proceso independiente de CodeReviewApp. El host controla las rutas del servidor y de la sesión; ninguna de ellas forma parte de los parámetros de las herramientas del agente.

Las compilaciones de desarrollo usan el runtime instalado; la publicación del servidor conserva PublishSelfContained=true para distribuir un ejecutable autónomo por plataforma.

McpTestConsole recibe el archivo de sesión como primer argumento. El modo --tools-only verifica herramientas y termina antes del ejemplo de llamada al modelo:

```powershell
dotnet run --project McpTestConsole -- C:/runtime/review-session.json --tools-only
```

## Herramientas

- get_review_context: identificador de revisión, repositorios y SHA declarados. No expone rutas locales y distingue Git de las herramientas WorkingTree.
- list_files_at_commit: archivos regulares permitidos en base o target, con ID de blob.
- read_file_at_commit: código literal completo o rango, con commit, blob, líneas y hash del fragmento devuelto.
- list_changed_files: cambios base/target filtrados. Los renombrados aparecen como eliminación y adición.
- get_file_diff: diff literal base/target de un archivo permitido, con contexto de 0 a 50 líneas. Desactiva drivers externos y textconv.
- search_content_at_commit: búsqueda Text o Regex en archivos relacionados del snapshot seleccionado. Indica cobertura parcial al alcanzar un límite.
- list_review_instructions: catálogo fijo de IDs `general`, `csharp`, `vbnet`, `sql`.
- get_review_instructions: instrucciones generales y del lenguaje solicitado, completas o error; no acepta URLs ni rutas de blobs.
- list_files: archivos permitidos del repositorio de la sesión.
- search_files: búsqueda de nombres por patrón y subdirectorio relativo.
- read_file: contenido literal completo o rango de líneas.
- search_content: texto literal o regex con timeout acotado.
- get_file_outline: clases, métodos y procedimientos de C#, VB.NET, SQL, JS y TS.
- get_session_summary: llamadas, bytes, tiempo y ubicaciones relativas de consultas completadas.

Los nombres de repositorio se obtienen de get_review_context. No hay herramientas para registrar repositorios, alterar rutas, cambiar SHA, clonar o modificar archivos.

## Respuestas parciales y errores

read_file devuelve file, content, lines.start, lines.end, source, contentHash, truncated y limitReason. Las líneas son 1-based e inclusivas. El contenido no incorpora mensajes de estado ni reemplaza el código por una explicación.

Listados y búsquedas devuelven colecciones con metadatos de cobertura. Si truncated=true, el consumidor debe solicitar un rango más pequeño o declarar la limitación; no debe tratar ese resultado como contenido completo.

Un rechazo devuelve success=false y un código: ACCESS_DENIED, FILE_NOT_FOUND, INVALID_ARGUMENT, CANCELLED, CALL_LIMIT, BYTE_LIMIT, TIME_LIMIT o REGEX_TIMEOUT. Un error no se presenta como un archivo vacío leído correctamente.

Git devuelve también GIT_READ_ERROR si no puede leer los commits fijados y UNSUPPORTED_CONTENT para enlaces, submódulos o contenido binario. Los listados omiten enlaces y submódulos; las búsquedas no presentan contenido binario como código. Nunca se ejecutan comandos proporcionados por el modelo. La entrada estándar de Git está aislada del transporte MCP.

## Instrucciones privadas

La sección `InstructionStorage` de appsettings contiene ubicación y límites, sin credenciales:

```json
"InstructionStorage": {
  "KeyVaultUri": "https://c3-keyvault.vault.azure.net/",
  "ConnectionStringSecretName": "Storage--ConnectionString",
  "ContainerName": "agent-documents",
  "Prefix": "review-config/copilot-instructions/",
  "MaxDocumentBytes": 262144
}
```

El proceso usa `DefaultAzureCredential` con la identidad local disponible para leer el secreto y accede a Storage de forma privada. La conexión queda en memoria. No crea contenedores ni modifica permisos. El catálogo se limita a `copilot-instructions.md` y los documentos `instructions/code-review-{csharp|vbnet|sql}-instructions.md` del prefijo configurado.

La descarga aplica `IfMatch` al ETag obtenido antes de leer. El primer contenido descargado correctamente se conserva durante la revisión. Si falta un documento, está vacío, cambia durante la descarga o excede los límites, se devuelve un error explícito; nunca reglas incompletas. `VersionId` puede ser nulo cuando el versionado no está habilitado. Este caché vive por proceso; el host debe iniciar un proceso por revisión. La carga obligatoria y el registro duradero de estas versiones en CodeReviewApp corresponden a la siguiente fase.

Validación manual de acceso real por stdio, sin llamar a modelos y mostrando solamente metadatos:

```powershell
dotnet run --project McpTestConsole -- C:/runtime/review-session.json --instructions csharp
```

## Pruebas

```powershell
dotnet test McpFileInspector.Tests/McpFileInspector.Tests.csproj -r win-x64 -p:SelfContained=false
```

Las pruebas automáticas usan directorios y repositorios Git temporales aislados; no dependen de C:/GHT ni llaman a modelos, Key Vault o Storage. Incluyen conexión real cliente-servidor por stdio, lecturas con HEAD distinto y archivos sin guardar, archivos históricos eliminados, diffs, búsquedas, política de lectura, enlaces, submódulos, contenido binario, límites, Unicode, cancelación y fijación de versiones de instrucciones con una fuente en memoria. La prueba manual de instrucciones sí consulta Azure.
