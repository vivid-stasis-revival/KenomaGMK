using System.Runtime.InteropServices;

namespace KenomaGMK.Native;

public static class NativeProcessBinding
{
    /// <summary>Call once on iOS before the first native engine operation, after linking the Rust archive into the app.</summary>
    public static void BindStaticIosLibrary() =>
        NativeLibrary.SetDllImportResolver(typeof(NoteMotion).Assembly, static (name, _, _) =>
            name == "kenoma_native" ? NativeLibrary.GetMainProgramHandle() : 0);
}
