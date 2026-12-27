namespace KenomaGMK.Runtime.Mpf;

/// <summary>使用独立于游戏素材的用例验证解析器和有界解释器。</summary>
internal static class MpfLanguageChecks
{
    internal static int Main(string[] args)
    {
        int checks = 0;
        void Check(bool condition, string name)
        {
            if (!condition) throw new InvalidDataException("MPF language regression failed: " + name);
            checks++;
        }
        void Reject(Action action, string name)
        {
            bool rejected = false;
            try
            {
                action();
            }
            catch (InvalidDataException)
            {
                rejected = true;
            }
            Check(rejected, name);
        }
        var received = new List<string>();
        var context = new MpfScriptLanguage.Context();
        context.Reset();
        context.Function = (_, args) =>
{
    received.Add((string)args[0]!);
    return 0d;
};
        // 即使内容与语法词元相同，这些字符串也必须保留字面含义。
        string[] literals = ["(", ")", "[", "]", "-", "!", "true", "false", ";", "if", "=", "||"];
        foreach (string literal in literals)
        {
            var script = MpfScriptLanguage.Parse("::Main::\nwrite_log(\"" + literal + "\");");
            script.Run(context, "main");
        }
        Check(received.SequenceEqual(literals), "operator/keyword string literals");
        Reject(() => MpfScriptLanguage.Parse("::Main::\nvar a = " + new string('(', 500) + "1" + new string(')', 500) + ";"),
            "deep parentheses fail safely");
        Reject(() => MpfScriptLanguage.Parse("::Main::\n" + new string('{', 500) + new string('}', 500)),
            "deep blocks fail safely");
        Reject(() => MpfScriptLanguage.Parse("::Main::\nvar a = " + new string('!', 500) + "1;"),
            "deep unary expressions fail safely");
        var deepTree = MpfScriptLanguage.Parse("::Main::\nvar a = " + string.Join("+", Enumerable.Repeat("1", 1000)) + ";");
        Reject(() => deepTree.Run(new(), "main"), "left associative AST evaluation bounded");
        var allocation = new MpfScriptLanguage.Context();
        allocation.Allocate(1_000_000);
        allocation.Reset();
        Reject(() => allocation.Allocate(1), "refresh does not reset allocation budget");
        var budget = new MpfScriptLanguage.Context();
        budget.AdvanceTick(0);
        for (int run = 0; run < 50; run++)
        {
            budget.Steps = 0;
            for (int step = 0; step < 100_000; step++) budget.Budget();
        }
        budget.Reset();
        budget.Steps = 0;
        budget.AdvanceTick(0);
        Reject(() => budget.Budget(), "refresh and repeated ranges cannot refill the same tick");
        budget.AdvanceTick(1);
        budget.Steps = 0;
        budget.Budget();
        Check(budget.Steps == 1, "advancing the simulation clock replenishes execution budget");
        var busyFrame = new MpfScriptLanguage.Context();
        Reject(() =>
{
    for (int i = 0; i <= 100_000; i++) busyFrame.Budget();
},
            "single invocation instruction cap remains enforced");
        var arrays = MpfScriptLanguage.Parse("::Main::\nvar a = [1,2,3];");
        var constrained = new MpfScriptLanguage.Context();
        constrained.Allocate(999_998);
        Reject(() => arrays.Run(constrained, "main"), "array literals charge before allocation");
        var logical = MpfScriptLanguage.Parse("::Main::\nvar a = 2 || 3; var b = -2 && 9; var c = 2 && 7; var d = 0 || 8;");
        var values = new MpfScriptLanguage.Context();
        logical.Run(values, "main");
        Check(Equals(values.Variables["a"], 2d) && Equals(values.Variables["b"], -2d)
            && Equals(values.Variables["c"], 7d) && Equals(values.Variables["d"], 8d), "logical operators preserve source operands");
        Reject(() => MpfScriptLanguage.Parse("::Main::\nvar a = 1 == \"1\";").Run(new(), "main"), "mixed equality rejects");
        Reject(() => MpfScriptLanguage.Parse("::Main::\nvar a = [] == [];").Run(new(), "main"), "array equality rejects");
        Reject(() => MpfScriptLanguage.Parse("::Main::\nif (false) missing();"), "unknown function in dead code rejects");
        Reject(() => MpfScriptLanguage.Parse("::Main::\nif (false) register_mod(\"a\",0);"), "init scope checked at parse time");
        Reject(() => MpfScriptLanguage.Parse("::Main::\nif (false) add_judge_cnt(0,1);"), "risk checked at parse time");
        var metadata = MpfScriptLanguage.Parse("#risk_level=high_risk\n#refresh_on_each_run=FALSE\n::Main::\nadd_judge_cnt(0,1);");
        Check(metadata.RiskLevel == "HIGH_RISK" && !metadata.RefreshOnEachRun, "metadata casing matches source");
        var library = MpfScriptLanguage.Parse("""
            ::Main::
            var a = array_create(2);
            array_insert(a, 9, 1);
            array_sort(a, 1);
            var field = struct_create();
            struct_set(field, "result", str_cat("v", to_str(array_pop(a))));
            var result = struct_get(field, "result");
            """);
        var state = new MpfScriptLanguage.Context();
        library.Run(state, "main");
        Check(Equals(state.Variables["result"], "v9"), "builtins share mutable containers and numeric formatting");
        MpfPlaybackChecks.Run();
        MpfOfflineRuntimeChecks.Run();
        MpfCatalogChecks.Run();
        CallbackFadeChecks.Run();
        MpfScheduleChecks.Run();
        MpfModCommandChecks.Run();
        MpfRandomChecks.Run();
        StarSkinChecks.Run();
        BaseTrackChecks.Run();
        CustomTimelineChecks.Run();
        StoryChecks.Run();
        PresentationChecks.Run();
        DefinitionChecks.Run();
        CatalogProfileChecks.Run();
        GimmickRuntimeChecks.Run();
        GameplayHudRendererChecks.Run();
        SteppedEngineAndLiveMpfChecks.Run();
        UnifiedEmitterChecks.Run();
        RoomLayerChecks.Run();
        SceneCompositionChecks.Run();
        RenderMigrationRuntimeChecks.Run();
        NativeTrackRuntimeChecks.Run(args.Contains("--require-native"));
        var roots = args.Where(a => a != "--require-native").ToArray();
        int files = 0;
        foreach (string root in roots)
        foreach (string file in Directory.EnumerateFiles(root, "*.vsmpf", SearchOption.AllDirectories))
        {
            MpfScriptLanguage.Parse(File.ReadAllText(file));
            files++;
        }
        if (roots.Length > 0)
        {
            Check(files > 0, "external corpus contains scripts");
            Console.WriteLine($"PASS MPF corpus: {files} scripts parsed");
        }
        Console.WriteLine("PASS MPF language: " + checks + " checks");
        return 0;
    }
}
