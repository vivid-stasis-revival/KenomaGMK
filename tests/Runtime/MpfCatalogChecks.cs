using KenomaGMK.Runtime.Mpf;

/// <summary>验证文件系统发现规则。每个用例仅写入独立临时目录。</summary>
internal static class MpfCatalogChecks
{
    internal static void Run()
    {
        string root = Directory.CreateTempSubdirectory("kenoma-mpf-").FullName;
        try
        {
            var missing = MpfSourceCatalog.FindFiles(root, "ENCORE");
            if (missing.Files.Count + missing.Errors.Count != 0) throw new InvalidDataException("missing cmpf");
            var dir = Directory.CreateDirectory(Path.Combine(root, "cmpf"));
            string global = Path.Combine(dir.FullName, "GLOBAL.wave.vsmpf");
            string local = Path.Combine(dir.FullName, "encore.wave.VSMPF");
            File.WriteAllText(global, "");
            File.WriteAllText(local, "");
            var selected = MpfSourceCatalog.FindFiles(root, "ENCORE");
            if (selected.Files["wave"] != local || selected.Files.ContainsKey("WAVE"))
                throw new InvalidDataException("selector/name casing");
            var crowded = MpfSourceCatalog.FindFiles(root, "ENCORE", 1);
            if (crowded.Files.Count != 0 || crowded.Errors.Count != 1) throw new InvalidDataException("partial result");
            if (MpfSourceCatalog.FindFiles(root, "FINALE", null).Files["wave"] != global)
                throw new InvalidDataException("global fallback");
            Console.WriteLine("PASS MPF source selection: 4 checks");
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}
