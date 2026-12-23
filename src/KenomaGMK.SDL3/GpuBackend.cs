#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace KenomaGMK.SDL3;

/// <summary>SDL_GPUShaderFormat bitmask flags (matches SDL3 C ABI).</summary>
[Flags]
public enum GpuShaderFormatFlags : uint
{
    Invalid = 0,
    Private = 1u << 0,
    SpirV = 1u << 1,
    Dxbc = 1u << 2,
    Dxil = 1u << 3,
    Msl = 1u << 4,
    MetalLib = 1u << 5
}

public enum GpuBackendPlatform
{
    MacOS,
    Windows,
    Linux,
    IOS,
    Android,
    Other
}

public enum RenderDriverMode
{
    AutoGpuWithFallback,
    RequireGpu,
    Software
}

public readonly record struct RenderDriverPreference(RenderDriverMode Mode, string? ExplicitGpuDriver);

public readonly record struct GpuBackendCandidate(string Driver, GpuShaderFormatFlags AcceptedFormats);

public readonly record struct GpuDeviceSelection(
    nint Handle,
    string Driver,
    PackedShaderFormat ShaderFormat,
    uint SupportedFormats,
    string DeviceName,
    string DriverDetail,
    string DriverVersion);

/// <summary>
/// Shared SDL3 GPU backend preference, candidate selection, driver/shader-format verification,
/// and window/offscreen device creation.
/// </summary>
public static class GpuBackend
{
    public const GpuShaderFormatFlags PortableRuntimeFormats =
        GpuShaderFormatFlags.SpirV | GpuShaderFormatFlags.Dxil | GpuShaderFormatFlags.Msl;

    public static GpuBackendPlatform CurrentPlatform()
    {
        if (OperatingSystem.IsIOS() || OperatingSystem.IsMacCatalyst()) return GpuBackendPlatform.IOS;
        if (OperatingSystem.IsMacOS()) return GpuBackendPlatform.MacOS;
        if (OperatingSystem.IsWindows()) return GpuBackendPlatform.Windows;
        if (OperatingSystem.IsAndroid()) return GpuBackendPlatform.Android;
        if (OperatingSystem.IsLinux()) return GpuBackendPlatform.Linux;
        return GpuBackendPlatform.Other;
    }

    /// <summary>Map an SDL_GPU driver name to the single shader format Kenoma generates for it.</summary>
    public static PackedShaderFormat ShaderFormatFor(string? driver) =>
        string.IsNullOrWhiteSpace(driver) ? default : driver.Trim().ToLowerInvariant() switch
        {
            "metal" => PackedShaderFormat.Msl,
            "direct3d12" => PackedShaderFormat.Dxil,
            "vulkan" => PackedShaderFormat.SpirV,
            _ => default
        };

    public static string EntryPointFor(PackedShaderFormat format) =>
        format == PackedShaderFormat.Msl ? "main0" : "main";

    public static string EntryPointFor(uint format) =>
        format is 16u or 32u ? "main0" : "main";

    /// <summary>Validate that an actual SDL_GPU device driver exposes the shader format Kenoma generates.</summary>
    public static PackedShaderFormat SelectShaderFormat(string? driver, uint supportedFormats)
    {
        PackedShaderFormat required = ShaderFormatFor(driver);
        if (required == default || (supportedFormats & (uint)required) == 0)
        {
            throw new PlatformNotSupportedException(
                $"SDL_GPU backend '{driver ?? "unknown"}' does not expose a compatible shader format " +
                $"(required: {(required == default ? "unsupported driver" : required.ToString())}, " +
                $"driver formats: {(GpuShaderFormatFlags)supportedFormats} [0x{supportedFormats:X}]).");
        }
        return required;
    }

    public static string DefaultDriver(GpuBackendPlatform platform) => platform switch
    {
        GpuBackendPlatform.MacOS or GpuBackendPlatform.IOS => "metal",
        GpuBackendPlatform.Windows => "direct3d12",
        GpuBackendPlatform.Linux or GpuBackendPlatform.Android => "vulkan",
        _ => throw new PlatformNotSupportedException(
            $"Kenoma SDL_GPU backend does not define a default driver for platform '{platform}'.")
    };

    public static string DefaultDriver() => DefaultDriver(CurrentPlatform());

    public static GpuBackendCandidate[] Candidates(GpuBackendPlatform platform, string? explicitDriver = null)
    {
        if (!string.IsNullOrWhiteSpace(explicitDriver))
        {
            string normalized = explicitDriver.Trim().ToLowerInvariant();
            PackedShaderFormat required = ShaderFormatFor(normalized);
            if (required == default)
                throw new PlatformNotSupportedException($"Unsupported explicit SDL_GPU driver '{explicitDriver}'.");
            return [new(normalized, (GpuShaderFormatFlags)required)];
        }

        return platform switch
        {
            GpuBackendPlatform.MacOS or GpuBackendPlatform.IOS =>
                [new("metal", GpuShaderFormatFlags.Msl | GpuShaderFormatFlags.MetalLib)],
            GpuBackendPlatform.Windows =>
                [
                    new("direct3d12", GpuShaderFormatFlags.Dxil | GpuShaderFormatFlags.Dxbc),
                    new("vulkan", GpuShaderFormatFlags.SpirV)
                ],
            GpuBackendPlatform.Linux or GpuBackendPlatform.Android =>
                [new("vulkan", GpuShaderFormatFlags.SpirV)],
            _ => throw new PlatformNotSupportedException(
                $"Kenoma SDL_GPU backend supports macOS/iOS (Metal), Windows (Direct3D 12/Vulkan), and Linux/Android (Vulkan); got '{platform}'.")
        };
    }

    public static GpuBackendCandidate[] Candidates(string? explicitDriver = null) =>
        Candidates(CurrentPlatform(), explicitDriver);

    /// <summary>
    /// Classify host render driver selection (e.g. SDL_RENDER_DRIVER) into automatic GPU with fallback,
    /// explicit GPU requirement, or explicit software rendering. Unknown non-empty values throw.
    /// </summary>
    public static RenderDriverPreference ParsePreference(string? preference)
    {
        if (string.IsNullOrWhiteSpace(preference))
            return new(RenderDriverMode.AutoGpuWithFallback, null);

        string normalized = preference.Trim().ToLowerInvariant();
        return normalized switch
        {
            "auto" => new(RenderDriverMode.AutoGpuWithFallback, null),
            "software" => new(RenderDriverMode.Software, null),
            "gpu" => new(RenderDriverMode.RequireGpu, null),
            "metal" or "direct3d12" or "vulkan" => new(RenderDriverMode.RequireGpu, normalized),
            _ => throw new PlatformNotSupportedException(
                $"Unsupported render driver preference '{preference}'. Expected empty/auto, 'gpu', 'software', 'metal', 'direct3d12', or 'vulkan'.")
        };
    }

    public static bool IsSoftwareVulkan(string? deviceName, string? driverName)
    {
        string id = $"{deviceName} {driverName}".ToLowerInvariant();
        return id.Contains("swiftshader") ||
               id.Contains("llvmpipe") ||
               id.Contains("lavapipe") ||
               id.Contains("software") ||
               id.Contains("basic render") ||
               (id.Contains("dozen") && id.Contains("microsoft basic"));
    }

    public static void ConfigureVulkanLoaderHintIfNeeded(string? explicitDriver)
    {
        if (!string.Equals(explicitDriver, "vulkan", StringComparison.OrdinalIgnoreCase) ||
            !OperatingSystem.IsMacOS() ||
            !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("SDL_VULKAN_LIBRARY")))
        {
            return;
        }
        string? vulkanSdk = Environment.GetEnvironmentVariable("VULKAN_SDK");
        string?[] roots = [string.IsNullOrEmpty(vulkanSdk) ? null : Path.Combine(vulkanSdk, "lib"), "/opt/homebrew/lib", "/usr/local/lib"];
        string? found = roots
            .Where(static r => !string.IsNullOrEmpty(r))
            .SelectMany(static r => new[] { Path.Combine(r!, "libvulkan.1.dylib"), Path.Combine(r!, "libMoltenVK.dylib") })
            .FirstOrDefault(File.Exists);
        if (found != null)
            SDL_SetHint("SDL_VULKAN_LIBRARY", found);
    }

    public static string GetDriverName(nint device)
    {
        if (device == 0) return "none";
        nint ptr = SDL_GetGPUDeviceDriver(device);
        return ptr == 0 ? "unknown" : Marshal.PtrToStringUTF8(ptr) ?? "unknown";
    }

    public static string LastSdlError()
    {
        nint ptr = SDL_GetError();
        string? text = ptr == 0 ? null : Marshal.PtrToStringUTF8(ptr);
        return string.IsNullOrWhiteSpace(text) ? "unknown SDL error" : text;
    }

    public static GpuDeviceSelection CreateForWindow(
        nint window,
        string? explicitDriver = null,
        bool debugMode = false,
        GpuShaderFormatFlags availableFormats = GpuShaderFormatFlags.Invalid,
        bool checkFormatSupport = true)
    {
        if (window == 0) throw new ArgumentException("SDL window handle cannot be zero.", nameof(window));
        if (TryCreateInternal(window, claimWindow: true, explicitDriver, debugMode, availableFormats, checkFormatSupport,
                out var selection, out var diagnostic))
            return selection;
        throw BuildCreationException(explicitDriver, diagnostic);
    }

    public static bool TryCreateForWindow(
        nint window,
        out GpuDeviceSelection selection,
        out string diagnostic,
        string? explicitDriver = null,
        bool debugMode = false,
        GpuShaderFormatFlags availableFormats = GpuShaderFormatFlags.Invalid,
        bool checkFormatSupport = true)
    {
        if (window == 0) throw new ArgumentException("SDL window handle cannot be zero.", nameof(window));
        return TryCreateInternal(window, claimWindow: true, explicitDriver, debugMode, availableFormats, checkFormatSupport,
            out selection, out diagnostic);
    }

    public static GpuDeviceSelection CreateOffscreen(
        string? explicitDriver = null,
        bool debugMode = false,
        GpuShaderFormatFlags availableFormats = GpuShaderFormatFlags.Invalid,
        bool checkFormatSupport = false)
    {
        if (TryCreateInternal(0, claimWindow: false, explicitDriver, debugMode, availableFormats, checkFormatSupport,
                out var selection, out var diagnostic))
            return selection;
        throw BuildCreationException(explicitDriver, diagnostic);
    }

    public static void Destroy(nint device, nint window = 0)
    {
        if (device == 0) return;
        SDL_WaitForGPUIdle(device);
        if (window != 0) SDL_ReleaseWindowFromGPUDevice(device, window);
        SDL_DestroyGPUDevice(device);
    }

    private static bool TryCreateInternal(
        nint window,
        bool claimWindow,
        string? explicitDriver,
        bool debugMode,
        GpuShaderFormatFlags availableFormats,
        bool checkFormatSupport,
        out GpuDeviceSelection selection,
        out string diagnostic)
    {
        selection = default;
        ConfigureVulkanLoaderHintIfNeeded(explicitDriver);
        GpuShaderFormatFlags provided = availableFormats == GpuShaderFormatFlags.Invalid
            ? PortableRuntimeFormats
            : availableFormats;

        GpuBackendCandidate[] candidates;
        try
        {
            candidates = Candidates(CurrentPlatform(), explicitDriver);
        }
        catch (PlatformNotSupportedException ex)
        {
            diagnostic = ex.Message;
            return false;
        }

        List<string> failures = [];
        foreach (var candidate in candidates)
        {
            string driver = candidate.Driver;
            GpuShaderFormatFlags candidateFormats = provided & candidate.AcceptedFormats;
            if (candidateFormats == GpuShaderFormatFlags.Invalid)
            {
                failures.Add($"{driver}: application provides no compatible shader format ({provided})");
                continue;
            }

            if (checkFormatSupport && !SDL_GPUSupportsShaderFormats((uint)candidateFormats, driver))
            {
                failures.Add($"{driver}: unsupported for shader formats {candidateFormats}: {LastSdlError()}");
                continue;
            }

            nint device = CreateCandidateDevice(driver, candidateFormats, debugMode);
            if (device == 0)
            {
                string reason = OperatingSystem.IsWindows() && driver.Equals("vulkan", StringComparison.OrdinalIgnoreCase)
                    ? "SDL_CreateGPUDeviceWithProperties failed (hardware Vulkan required)"
                    : "SDL_CreateGPUDevice failed";
                failures.Add($"{driver}: {reason}: {LastSdlError()}");
                continue;
            }

            TryGetDeviceInfo(device, out string devName, out string drvDetail, out string drvVersion);
            if (OperatingSystem.IsWindows() &&
                driver.Equals("vulkan", StringComparison.OrdinalIgnoreCase) &&
                IsSoftwareVulkan(devName, drvDetail))
            {
                SDL_DestroyGPUDevice(device);
                failures.Add($"vulkan: software Vulkan rejected ({devName}, driver {drvDetail}); hardware Vulkan required");
                continue;
            }

            string actualDriver = GetDriverName(device);
            uint supportedFormats = SDL_GetGPUShaderFormats(device);
            PackedShaderFormat selectedFormat;
            try
            {
                selectedFormat = SelectShaderFormat(actualDriver, supportedFormats);
            }
            catch (PlatformNotSupportedException ex)
            {
                SDL_DestroyGPUDevice(device);
                failures.Add($"{driver}: {ex.Message}");
                continue;
            }

            if (claimWindow && !SDL_ClaimWindowForGPUDevice(device, window))
            {
                string claimError = LastSdlError();
                SDL_DestroyGPUDevice(device);
                failures.Add($"{driver}: SDL_ClaimWindowForGPUDevice failed: {claimError}");
                continue;
            }

            selection = new GpuDeviceSelection(
                device,
                actualDriver,
                selectedFormat,
                supportedFormats,
                devName,
                drvDetail,
                drvVersion);
            diagnostic = "";
            return true;
        }

        diagnostic = failures.Count == 0
            ? "No SDL_GPU backend candidates were available."
            : string.Join(Environment.NewLine, failures);
        return false;
    }

    private static Exception BuildCreationException(string? explicitDriver, string details)
    {
        if (!string.IsNullOrWhiteSpace(explicitDriver))
        {
            string normalized = explicitDriver.Trim().ToLowerInvariant();
            string hint = normalized != "vulkan" ? ""
                : OperatingSystem.IsMacOS()
                    ? "macOS reaches Vulkan through MoltenVK. Install molten-vk and vulkan-loader, or set SDL_VULKAN_LIBRARY to libvulkan.1.dylib."
                : OperatingSystem.IsWindows()
                    ? "Hardware-accelerated Vulkan is required on Windows; software renderers (Dozen/WARP, Lavapipe, SwiftShader) are rejected."
                    : "";
            return new PlatformNotSupportedException(
                $"Explicit GPU backend '{explicitDriver}' could not be initialized (fallback disabled)." +
                Environment.NewLine + details +
                (hint.Length == 0 ? "" : Environment.NewLine + hint));
        }

        if (OperatingSystem.IsWindows())
        {
            return new PlatformNotSupportedException(
                "No supported hardware graphics backend (Direct3D 12 or hardware Vulkan) is available." +
                Environment.NewLine + details);
        }

        return new PlatformNotSupportedException(
            "Unable to initialize an SDL_GPU backend." + Environment.NewLine + details);
    }

    private static nint CreateCandidateDevice(string driver, GpuShaderFormatFlags formats, bool debugMode)
    {
        if (!OperatingSystem.IsWindows() || !driver.Equals("vulkan", StringComparison.OrdinalIgnoreCase))
            return SDL_CreateGPUDevice((uint)formats, debugMode, driver);

        uint props = SDL_CreateProperties();
        if (props == 0) return 0;
        try
        {
            bool ok = true;
            ok &= SDL_SetStringProperty(props, "SDL.gpu.device.create.name", driver);
            ok &= SDL_SetBooleanProperty(props, "SDL.gpu.device.create.debugmode", debugMode);
            ok &= SDL_SetBooleanProperty(props, "SDL.gpu.device.create.shaders.spirv",
                (formats & GpuShaderFormatFlags.SpirV) != 0);
            ok &= SDL_SetBooleanProperty(props, "SDL.gpu.device.create.vulkan.requirehardwareacceleration", true);
            return ok ? SDL_CreateGPUDeviceWithProperties(props) : 0;
        }
        finally
        {
            SDL_DestroyProperties(props);
        }
    }

    private static bool TryGetDeviceInfo(nint device, out string name, out string driverName, out string driverVersion)
    {
        name = driverName = driverVersion = "unknown";
        try
        {
            uint props = SDL_GetGPUDeviceProperties(device);
            if (props == 0) return false;
            string Read(string key)
            {
                nint ptr = SDL_GetStringProperty(props, key, null);
                return ptr == 0 ? "unknown" : Marshal.PtrToStringUTF8(ptr) ?? "unknown";
            }
            name = Read("SDL.gpu.device.name");
            driverName = Read("SDL.gpu.device.driver_name");
            driverVersion = Read("SDL.gpu.device.driver_version");
            return true;
        }
        catch (EntryPointNotFoundException)
        {
            return false;
        }
    }

    [DllImport(SdlLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool SDL_SetHint(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string name,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string? value);

    [DllImport(SdlLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool SDL_GPUSupportsShaderFormats(
        uint formatFlags,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string? name);

    [DllImport(SdlLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint SDL_CreateGPUDevice(
        uint formatFlags,
        [MarshalAs(UnmanagedType.I1)] bool debugMode,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string? name);

    [DllImport(SdlLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
    private static extern uint SDL_CreateProperties();

    [DllImport(SdlLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
    private static extern void SDL_DestroyProperties(uint props);

    [DllImport(SdlLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool SDL_SetBooleanProperty(
        uint props,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string name,
        [MarshalAs(UnmanagedType.I1)] bool value);

    [DllImport(SdlLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool SDL_SetStringProperty(
        uint props,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string name,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string? value);

    [DllImport(SdlLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint SDL_CreateGPUDeviceWithProperties(uint props);

    [DllImport(SdlLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
    private static extern void SDL_DestroyGPUDevice(nint device);

    [DllImport(SdlLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint SDL_GetGPUDeviceDriver(nint device);

    [DllImport(SdlLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
    private static extern uint SDL_GetGPUShaderFormats(nint device);

    [DllImport(SdlLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
    private static extern uint SDL_GetGPUDeviceProperties(nint device);

    [DllImport(SdlLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint SDL_GetStringProperty(
        uint props,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string name,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string? defaultValue);

    [DllImport(SdlLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool SDL_ClaimWindowForGPUDevice(nint device, nint window);

    [DllImport(SdlLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
    private static extern void SDL_ReleaseWindowFromGPUDevice(nint device, nint window);

    [DllImport(SdlLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool SDL_WaitForGPUIdle(nint device);

    [DllImport(SdlLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint SDL_GetError();
}
