using System.Xml.Linq;
using Xunit;

namespace CodexMonitor.Tests;

public sealed class ProjectArchitectureTests
{
    [Theory]
    [InlineData("CodexMonitor.Core", "net10.0", "")]
    [InlineData("CodexMonitor.Infrastructure", "net10.0", "CodexMonitor.Core")]
    [InlineData("CodexMonitor.App", "net10.0-windows", "CodexMonitor.Core,CodexMonitor.Infrastructure")]
    public void ProjectsKeepTheDeclaredArchitecture(string projectName, string framework, string dependencies)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "ProjectFiles", $"{projectName}.csproj");
        var project = XDocument.Load(path);
        var references = project.Descendants("ProjectReference")
            .Select(reference => Path.GetFileNameWithoutExtension((string?)reference.Attribute("Include")))
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(framework, (string?)Assert.Single(project.Descendants("TargetFramework")));
        Assert.Equal(dependencies.Split(',', StringSplitOptions.RemoveEmptyEntries), references);

        if (projectName == "CodexMonitor.App")
        {
            Assert.Equal("true", (string?)Assert.Single(project.Descendants("UseWPF")));
        }
        else
        {
            Assert.Empty(project.Descendants("UseWPF"));
            Assert.Empty(project.Descendants("FrameworkReference"));
        }
    }
}
