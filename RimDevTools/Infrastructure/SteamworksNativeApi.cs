using System.Globalization;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using System.Text;

namespace RimDevTools;

internal sealed record SteamworksNativeDiagnostics(string NativeLibraryPath)
{
    public string? InitializationEntryPoint { get; set; }
    public int? NativeInitResult { get; set; }
    public string? NativeError { get; set; }
    public Dictionary<string, string> InterfaceExports { get; init; } = [];
    public List<string> AttemptedExports { get; init; } = [];
    public List<string> MissingExports { get; init; } = [];
    public int ItemDetailsSize { get; set; }
    public int QueryCompletedSize { get; set; }
}

internal sealed class SteamworksNativeException(string code, string message, SteamworksNativeDiagnostics diagnostics)
    : Exception($"{message}; DLL={diagnostics.NativeLibraryPath}; attempted=[{string.Join(", ", diagnostics.AttemptedExports)}]; missing=[{string.Join(", ", diagnostics.MissingExports)}]")
{
    internal string Code { get; } = code;
    internal SteamworksNativeDiagnostics Diagnostics { get; } = diagnostics;
}

// UGC021 adds a uint64 to SteamUGCDetails_t and a bool to SetItemTags. Keep explicit
// versions for these layouts. Utils uses named flat functions from the same DLL.
internal sealed class SteamworksNativeApi(Func<string, IntPtr> resolve, string nativePath, Func<string[]>? readUtilsExports = null)
{
    private const string UtilsAccessorPrefix = "SteamAPI_SteamUtils_v";

    internal SteamworksNativeDiagnostics Diagnostics { get; } = new(Path.GetFullPath(nativePath));
    internal bool ModernUgc => Diagnostics.InterfaceExports["UGC"] == "SteamAPI_SteamUGC_v021";

    internal T? TryBind<T>(string name) where T : Delegate
    {
        if (!Diagnostics.AttemptedExports.Contains(name)) Diagnostics.AttemptedExports.Add(name);
        var address = resolve(name);
        if (address != IntPtr.Zero) return Marshal.GetDelegateForFunctionPointer<T>(address);
        if (!Diagnostics.MissingExports.Contains(name)) Diagnostics.MissingExports.Add(name);
        return null;
    }

    internal T Bind<T>(string name) where T : Delegate => TryBind<T>(name)
        ?? throw Failure("STEAMWORKS_API_UNSUPPORTED", "缺少原生入口: " + name);

    internal void SelectInterfaces()
    {
        Select("User", "SteamAPI_SteamUser_v023", "SteamAPI_SteamUser_v021");
        SelectUtils();
        Select("UGC", "SteamAPI_SteamUGC_v021", "SteamAPI_SteamUGC_v016");
        Select("Apps", "SteamAPI_SteamApps_v009", "SteamAPI_SteamApps_v008");
        Select("Friends", "SteamAPI_SteamFriends_v018", "SteamAPI_SteamFriends_v017");
        Diagnostics.ItemDetailsSize = ModernUgc ? 9784 : 9776;
        Diagnostics.QueryCompletedSize = 280;
        if (Marshal.SizeOf<SteamworksClient.ItemDetails>() != 9776
            || Marshal.SizeOf<SteamworksClient.ModernItemDetails>() != 9784
            || Marshal.SizeOf<SteamworksClient.QueryCompleted>() != Diagnostics.QueryCompletedSize)
            throw Failure("STEAMWORKS_ABI_UNSUPPORTED", "Steamworks Windows x64 ABI 布局不匹配");
    }

    private void SelectUtils()
    {
        string[] names;
        try { names = readUtilsExports?.Invoke() ?? ReadUtilsExports(Diagnostics.NativeLibraryPath); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or BadImageFormatException)
        {
            throw Failure("STEAMWORKS_API_UNSUPPORTED", "无法读取 SteamUtils 导出表: " + ex.Message);
        }

        var candidates = names.Where(name => name.StartsWith(UtilsAccessorPrefix, StringComparison.Ordinal))
            .Select(name => (Name: name, Version: uint.TryParse(name.AsSpan(UtilsAccessorPrefix.Length),
                NumberStyles.None, CultureInfo.InvariantCulture, out var version) ? version : 0))
            .Where(export => export.Version >= 10)
            .OrderByDescending(export => export.Version)
            .Select(export => export.Name)
            .ToArray();
        if (candidates.Length == 0)
            throw Failure("STEAMWORKS_API_UNSUPPORTED", "DLL 未导出 SteamUtils v010 或更高版本的客户端入口");

        Select("Utils", candidates);
        _ = Bind<SteamworksClient.AppIdCall>("SteamAPI_ISteamUtils_GetAppID");
        _ = Bind<SteamworksClient.CompletedCall>("SteamAPI_ISteamUtils_IsAPICallCompleted");
        _ = Bind<SteamworksClient.ResultCall>("SteamAPI_ISteamUtils_GetAPICallResult");
    }

    private static string[] ReadUtilsExports(string path)
    {
        using var stream = File.OpenRead(path);
        using var pe = new PEReader(stream);
        if (pe.PEHeaders.PEHeader is not { ExportTableDirectory: var directory } || directory.Size == 0) return [];
        if (directory.RelativeVirtualAddress <= 0) throw new BadImageFormatException("Invalid PE export directory address");
        var exports = pe.GetSectionData(directory.RelativeVirtualAddress).GetReader();
        if (directory.Size < 40 || exports.Length < 40) throw new BadImageFormatException("PE export directory is truncated");
        // IMAGE_EXPORT_DIRECTORY: NumberOfNames at offset 24, AddressOfNames at 32.
        exports.Offset = 24;
        var nameCount = exports.ReadUInt32();
        if (nameCount == 0) return [];
        exports.Offset = 32;
        var nameTableAddress = exports.ReadInt32();
        if (nameTableAddress <= 0) throw new BadImageFormatException("Invalid PE export name table address");
        var names = pe.GetSectionData(nameTableAddress).GetReader();
        if (nameCount > names.Length / sizeof(int)) throw new BadImageFormatException("PE export name table is truncated");

        var utilsExports = new List<string>();
        for (uint i = 0; i < nameCount; i++)
        {
            var nameAddress = names.ReadInt32();
            if (nameAddress <= 0) throw new BadImageFormatException("Invalid PE export name address");
            var nameBlock = pe.GetSectionData(nameAddress);
            // A UInt32 version needs at most ten decimal digits followed by the NUL.
            var name = nameBlock.GetContent(0, Math.Min(nameBlock.Length, UtilsAccessorPrefix.Length + 11)).AsSpan();
            if (!name.StartsWith("SteamAPI_SteamUtils_v"u8)) continue;
            var end = name.IndexOf((byte)0);
            if (end >= 0) utilsExports.Add(Encoding.ASCII.GetString(name[..end]));
        }
        return utilsExports.ToArray();
    }

    private void Select(string kind, params string[] candidates)
    {
        foreach (var name in candidates)
            if (TryBind<SteamworksClient.InterfaceCall>(name) is not null)
            {
                Diagnostics.InterfaceExports[kind] = name;
                return;
            }
        throw Failure("STEAMWORKS_API_UNSUPPORTED", $"没有受支持的 {kind} 接口，已尝试: {string.Join(", ", candidates)}");
    }

    internal IntPtr Interface(string kind)
    {
        var name = Diagnostics.InterfaceExports[kind];
        var pointer = Bind<SteamworksClient.InterfaceCall>(name)();
        if (pointer == IntPtr.Zero) throw Failure("STEAMWORKS_INTERFACE_UNAVAILABLE", name + " 返回空接口");
        return pointer;
    }

    internal void Initialize()
    {
        // Valve recommends InitFlat for dynamic bindings. ESteamAPIInitResult is int32;
        // SteamErrMsg is char[1024], encoded as UTF-8, and success is zero.
        if (TryBind<InitFlat>("SteamAPI_InitFlat") is { } flat)
        {
            Diagnostics.InitializationEntryPoint = "SteamAPI_InitFlat";
            var error = new byte[1024];
            var result = flat(error);
            Diagnostics.NativeInitResult = result;
            Diagnostics.NativeError = SteamworksClient.Utf8(error);
            if (result != 0) throw Failure("STEAMWORKS_INIT_FAILED", $"SteamAPI_InitFlat 失败: ESteamAPIInitResult={result}, {Diagnostics.NativeError}");
            return;
        }
        if (TryBind<SteamworksClient.NativeBool>("SteamAPI_Init") is { } legacy)
        {
            Diagnostics.InitializationEntryPoint = "SteamAPI_Init";
            if (!legacy()) throw Failure("STEAMWORKS_INIT_FAILED", "SteamAPI_Init 失败；请检查 Steam 登录、游戏许可与进程权限");
            return;
        }
        throw Failure("STEAMWORKS_API_UNSUPPORTED", "没有受支持的初始化入口，已尝试 SteamAPI_InitFlat、SteamAPI_Init");
    }

    internal SteamworksNativeException Failure(string code, string message) => new(code, message, Diagnostics);

    internal SteamworksClient.ItemDetails ReadDetails(IntPtr ugc, ulong query, uint index)
    {
        var read = Bind<SteamworksClient.ReadQueryBuffer>("SteamAPI_ISteamUGC_GetQueryUGCResult");
        var buffer = Marshal.AllocHGlobal(Diagnostics.ItemDetailsSize);
        try
        {
            SteamworksClient.Require(read(ugc, query, index, buffer), "GetQueryUGCResult");
            return Marshal.PtrToStructure<SteamworksClient.ItemDetails>(buffer);
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    internal bool SetItemTags(IntPtr ugc, ulong update, ref SteamworksClient.TagArray tags)
        => ModernUgc
            ? Bind<SteamworksClient.ModernTagsCall>("SteamAPI_ISteamUGC_SetItemTags")(ugc, update, ref tags, false)
            : Bind<SteamworksClient.LegacyTagsCall>("SteamAPI_ISteamUGC_SetItemTags")(ugc, update, ref tags);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate int InitFlat([Out] byte[] error);
}
