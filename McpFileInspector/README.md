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

Las herramientas actuales consultan el **directorio de trabajo**. La sesión conserva los SHA base y target, pero aún no existen herramientas para leerlos desde Git. La siguiente fase incorpora esa lectura y las instrucciones privadas de Azure Storage. No debe presentarse una lectura actual como evidencia verificada del target.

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

- get_review_context: identificador de revisión, repositorios y SHA declarados. No expone rutas locales y anuncia ReadMode=WorkingTree.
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

## Pruebas

```powershell
dotnet test McpFileInspector.Tests/McpFileInspector.Tests.csproj -r win-x64 -p:SelfContained=false
```

Las pruebas usan directorios temporales aislados; no dependen de C:/GHT ni llaman a modelos, Key Vault o Storage. Incluyen una conexión real cliente-servidor por stdio, validación del alcance, filtros, enlaces de directorio, límites, Unicode, concurrencia, cancelación y rangos de líneas.
