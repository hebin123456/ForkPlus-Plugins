using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using ForkPlus.Plugins.Abstractions;
using Xunit;

namespace ForkPlus.Plugins.Tests;

public class MetadataTests
{
    public static IEnumerable<object[]> Manifests()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "ForkPlus.Plugins.slnx")))
            root = root.Parent;
        if (root == null) throw new DirectoryNotFoundException("ForkPlus.Plugins.slnx");
        foreach (var dir in Directory.EnumerateDirectories(Path.Combine(root.FullName, "plugins")))
            yield return new object[] { Path.Combine(dir, "plugin.json") };
    }

    [Theory]
    [MemberData(nameof(Manifests))]
    public void PluginMatchesManifestAndAssembly(string path)
    {
        using var manifest = JsonDocument.Parse(File.ReadAllBytes(path));
        var root = manifest.RootElement;
        var assembly = Assembly.Load(root.GetProperty("assembly").GetString());
        var pluginType = Assert.Single(assembly.GetExportedTypes().Where(t =>
            !t.IsAbstract && typeof(IDiffViewPlugin).IsAssignableFrom(t)));
        var plugin = (IDiffViewPlugin)Activator.CreateInstance(pluginType);
        Assert.Equal(root.GetProperty("id").GetString(), plugin.Id);
        string version = root.GetProperty("version").GetString();
        Assert.Equal(version, assembly.GetName().Version.ToString(3));
        Assert.Equal(version, Assert.IsAssignableFrom<IPluginMetadata>(plugin).Version);
    }
}
