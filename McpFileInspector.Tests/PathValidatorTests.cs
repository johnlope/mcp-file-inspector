using McpFileInspector.Tests.Fixtures;

namespace McpFileInspector.Tests;

public class PathValidatorTests
{
    [Fact]
    public void AcceptsExistingAllowedFile()
    {
        using var fixture = new ConfigurationFixture();
        var file = fixture.Write("src/test.cs", "class Test {}");
        Assert.Equal(file, fixture.Paths().ValidateAndResolvePath("TestRepo", "src/test.cs"));
    }

    [Fact]
    public void RepositoryMustBeInHostSession()
    {
        using var fixture = new ConfigurationFixture();
        Assert.Throws<UnauthorizedAccessException>(() => fixture.Paths().GetRepositoryRoot("OtherRepo"));
    }

    [Theory]
    [InlineData("../outside.cs")]
    [InlineData("../root-sibling/file.cs")]
    [InlineData("C:/Windows/test.cs")]
    [InlineData("test.cs:alternate-stream")]
    public void RejectsEscapesAndAbsolutePaths(string relative)
    {
        using var fixture = new ConfigurationFixture();
        Assert.Throws<UnauthorizedAccessException>(() => fixture.Paths().ValidateAndResolvePath("TestRepo", relative));
    }

    [Fact]
    public void DoesNotAcceptSiblingWithSamePrefix()
    {
        using var fixture = new ConfigurationFixture();
        Assert.Throws<UnauthorizedAccessException>(() => fixture.Paths().ValidateAbsolutePath(fixture.Root + "-other/test.cs"));
    }

    [Theory]
    [InlineData("bin/test.cs")]
    [InlineData("obj/nested/test.cs")]
    [InlineData(".git/test.cs")]
    [InlineData("appsettings.json")]
    [InlineData("nested/appsettings.json")]
    [InlineData("sample.generated.cs")]
    [InlineData("bundle.min.js")]
    [InlineData("binary.exe")]
    public void DirectReadCannotBypassFilters(string relative)
    {
        using var fixture = new ConfigurationFixture();
        fixture.Write(relative, "not allowed");
        Assert.Throws<UnauthorizedAccessException>(() => fixture.Paths().ValidateAndResolvePath("TestRepo", relative));
    }

    [Fact]
    public void RejectsMissingFiles()
    {
        using var fixture = new ConfigurationFixture();
        Assert.Throws<FileNotFoundException>(() => fixture.Paths().ValidateAndResolvePath("TestRepo", "missing.cs"));
    }

    [Fact]
    public void RejectsDirectoryLinkOutsideRepository()
    {
        using var fixture = new ConfigurationFixture();
        using var other = new ConfigurationFixture();
        other.Write("outside.cs", "outside");
        var link = Path.Combine(fixture.Root, "linked");

        if (OperatingSystem.IsWindows())
        {
            var start = new System.Diagnostics.ProcessStartInfo("cmd.exe") { UseShellExecute = false, CreateNoWindow = true };
            foreach (var argument in new[] { "/c", "mklink", "/J", link, other.Root }) start.ArgumentList.Add(argument);
            using var process = System.Diagnostics.Process.Start(start)!;
            process.WaitForExit();
            Assert.Equal(0, process.ExitCode);
        }
        else Directory.CreateSymbolicLink(link, other.Root);

        try
        {
            Assert.Throws<UnauthorizedAccessException>(() => fixture.Paths().ValidateAndResolvePath("TestRepo", "linked/outside.cs"));
        }
        finally
        {
            // Retirar solo el enlace creado en este fixture, sin seguir ni borrar su destino.
            Assert.StartsWith(fixture.Root + Path.DirectorySeparatorChar, link);
            Directory.Delete(link);
        }
    }
}
