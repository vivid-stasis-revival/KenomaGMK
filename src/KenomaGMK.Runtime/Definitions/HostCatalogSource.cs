using System.Reflection;
using KenomaGMK.Core;

namespace KenomaGMK.Runtime.Definitions;

/// <summary>The host supplies reference data. The public engine contains parsers and schemas, not the game catalog.</summary>
public static class HostCatalogSource
{
    static Func<string,string?>? fallback;

    public static void Register(Func<string,string?>? read) => Volatile.Write(ref fallback,read);

    public static void RegisterHost(Assembly host,Func<string?> assetDirectory) => Register(name =>
    {
        if (ReadFile(name,assetDirectory()) is { } disk) return disk;
        using var input=host.GetManifestResourceStream("HostCatalog."+name);
        if(input==null)return null;
        using var reader=new StreamReader(input);
        return reader.ReadToEnd();
    });

    static string? ReadFile(string name,string? root)
    {
        if(string.IsNullOrEmpty(root))return null;
        string path;
        try { path=ResourcePaths.ContainedFile(root,"Catalog/"+name); }
        catch(FileNotFoundException) { return null; }
        return ResourcePaths.ReadText(path);
    }

    internal static string? Read(string name,string? explicitRoot=null) =>
        ReadFile(name,explicitRoot) ?? Volatile.Read(ref fallback)?.Invoke(name);
}
