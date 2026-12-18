using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Ipc.Exceptions;

namespace SkinStudio.Ipc;

/// <summary>
/// The parts of Penumbra's public IPC Body Studio uses (labels and types as in Penumbra.Api 5: most labels end in ".V5", but the resolver's do not): reading what your
/// character wears, the live preview (a temporary mod) and saving the result as a mod. Every call must run on the
/// framework thread.
/// </summary>
public sealed class PenumbraIpc : IDisposable
{
    public const int TexBc7Tex = 7;
    public const string Tag = "SkinStudio";
    public const int PreviewPriority = 9999;

    private readonly ICallGateSubscriber<(int, int)> apiVersion;
    private readonly ICallGateSubscriber<string> modDirectory;
    private readonly ICallGateSubscriber<int, (bool, bool, (Guid, string))> collectionForObject;
    private readonly ICallGateSubscriber<ushort[], Dictionary<string, HashSet<string>>?[]> resourcePaths;
    private readonly ICallGateSubscriber<string, string> resolvePlayerPath;
    private readonly ICallGateSubscriber<string, int, string> resolveObjectPath;
    private readonly ICallGateSubscriber<string, Guid, Dictionary<string, string>, string, int, int> addTempMod;
    private readonly ICallGateSubscriber<string, Guid, int, int> removeTempMod;
    private readonly ICallGateSubscriber<int, int, object> redrawObject;
    private readonly ICallGateSubscriber<byte[], int, string, int, bool, Task> convertTextureData;
    private readonly ICallGateSubscriber<string, int> addMod;
    private readonly ICallGateSubscriber<string, string, int> reloadMod;
    private readonly ICallGateSubscriber<Guid, string, string, bool, int> trySetMod;
    private readonly ICallGateSubscriber<Guid, string, string, int, int> trySetModPriority;
    private readonly ICallGateSubscriber<Guid, bool, bool, int, (int, Dictionary<string, (bool, int, Dictionary<string, List<string>>, bool, bool)>?)> allModSettings;
    // Events (Penumbra.Api IpcSubscribers): ModSettingChange is sent as its int value.
    private readonly ICallGateSubscriber<int, Guid, string, bool, object> settingChanged;
    private readonly ICallGateSubscriber<object> initialized;
    private readonly ICallGateSubscriber<object> disposed;

    /// <summary>
    /// A mod's settings changed in a collection (enabled, priority, options, inheritance or its files edited):
    /// collection and mod folder. Temporary mods and settings (the live preview, sync plugins) are left out.
    /// </summary>
    public event Action<Guid, string>? ModSettingsChanged;
    /// <summary>Penumbra was loaded again (temporary mods are gone) or unloaded.</summary>
    public event Action<bool>? Restarted;

    public PenumbraIpc(IDalamudPluginInterface pi)
    {
        apiVersion = pi.GetIpcSubscriber<(int, int)>("Penumbra.ApiVersion.V5");
        modDirectory = pi.GetIpcSubscriber<string>("Penumbra.GetModDirectory");
        collectionForObject = pi.GetIpcSubscriber<int, (bool, bool, (Guid, string))>("Penumbra.GetCollectionForObject.V5");
        resourcePaths = pi.GetIpcSubscriber<ushort[], Dictionary<string, HashSet<string>>?[]>("Penumbra.GetGameObjectResourcePaths.V5");
        resolvePlayerPath = pi.GetIpcSubscriber<string, string>("Penumbra.ResolvePlayerPath");
        resolveObjectPath = pi.GetIpcSubscriber<string, int, string>("Penumbra.ResolveGameObjectPath");
        addTempMod = pi.GetIpcSubscriber<string, Guid, Dictionary<string, string>, string, int, int>("Penumbra.AddTemporaryMod.V5");
        removeTempMod = pi.GetIpcSubscriber<string, Guid, int, int>("Penumbra.RemoveTemporaryMod.V5");
        redrawObject = pi.GetIpcSubscriber<int, int, object>("Penumbra.RedrawObject.V5");
        convertTextureData = pi.GetIpcSubscriber<byte[], int, string, int, bool, Task>("Penumbra.ConvertTextureData");
        addMod = pi.GetIpcSubscriber<string, int>("Penumbra.AddMod.V5");
        reloadMod = pi.GetIpcSubscriber<string, string, int>("Penumbra.ReloadMod.V5");
        trySetMod = pi.GetIpcSubscriber<Guid, string, string, bool, int>("Penumbra.TrySetMod.V5");
        trySetModPriority = pi.GetIpcSubscriber<Guid, string, string, int, int>("Penumbra.TrySetModPriority.V5");
        allModSettings = pi.GetIpcSubscriber<Guid, bool, bool, int, (int, Dictionary<string, (bool, int, Dictionary<string, List<string>>, bool, bool)>?)>("Penumbra.GetAllModSettings");
        settingChanged = pi.GetIpcSubscriber<int, Guid, string, bool, object>("Penumbra.ModSettingChanged.V5");
        initialized = pi.GetIpcSubscriber<object>("Penumbra.Initialized");
        disposed = pi.GetIpcSubscriber<object>("Penumbra.Disposed");
        settingChanged.Subscribe(OnSettingChanged);
        initialized.Subscribe(OnInitialized);
        disposed.Subscribe(OnDisposed);
    }

    public void Dispose()
    {
        settingChanged.Unsubscribe(OnSettingChanged);
        initialized.Unsubscribe(OnInitialized);
        disposed.Unsubscribe(OnDisposed);
    }

    // ModSettingChange (Penumbra.Api Enums/ModSettingChange.cs): 6 = TemporaryMod, 8 = TemporarySetting.
    private void OnSettingChanged(int type, Guid collection, string mod, bool inherited)
    {
        if (type is 6 or 8)
            return;
        ModSettingsChanged?.Invoke(collection, mod);
    }

    private void OnInitialized()
    {
        availableChecked = DateTime.MinValue;
        Restarted?.Invoke(true);
    }

    private void OnDisposed()
    {
        availableChecked = DateTime.MinValue;
        Restarted?.Invoke(false);
    }

    private bool available;
    private DateTime availableChecked;

    /// <summary>True when Penumbra is loaded and speaks API 5. Asked at most once a second (the window asks every frame).</summary>
    public bool Available
    {
        get
        {
            if (DateTime.UtcNow - availableChecked < TimeSpan.FromSeconds(1))
                return available;
            availableChecked = DateTime.UtcNow;
            try { available = apiVersion.InvokeFunc().Item1 == 5; }
            catch { available = false; }
            return available;
        }
    }

    public string ModDirectory() => modDirectory.InvokeFunc();

    /// <summary>Penumbra's API version (breaking, features), or null when it does not answer.</summary>
    public (int Breaking, int Features)? ApiVersion()
    {
        try { return apiVersion.InvokeFunc(); }
        catch { return null; }
    }

    /// <summary>The collection your character (object 0) uses, or null.</summary>
    public (Guid Id, string Name)? PlayerCollection()
    {
        var (valid, _, c) = collectionForObject.InvokeFunc(0);
        return valid ? c : null;
    }

    /// <summary>Files your character uses now: actual file (disk path or game path) → the game paths it stands for.</summary>
    public Dictionary<string, HashSet<string>>? PlayerResources() =>
        resourcePaths.InvokeFunc(new ushort[] { 0 }) is { Length: > 0 } r ? r[0] : null;

    /// <summary>
    /// The file your character's collection uses for a game path (a disk path when a mod replaces it). Resolved for
    /// your character itself (object 0), so it follows the collection it really uses (an individual assignment, for
    /// instance), not only the one assigned to "Your Character".
    /// </summary>
    public string ResolvePlayer(string gamePath)
    {
        try
        {
            return resolveObjectPath.InvokeFunc(gamePath, 0);
        }
        catch (Exception ex) when (ex is IpcNotReadyError or IpcError)
        {
            return resolvePlayerPath.InvokeFunc(gamePath);
        }
    }

    public int AddTemporaryMod(Guid collection, Dictionary<string, string> files) =>
        addTempMod.InvokeFunc(Tag, collection, files, string.Empty, PreviewPriority);

    public int RemoveTemporaryMod(Guid collection) => removeTempMod.InvokeFunc(Tag, collection, PreviewPriority);

    public void RedrawPlayer() => redrawObject.InvokeAction(0, 0);

    /// <summary>Writes RGBA pixels as a texture with Penumbra's texture tools (BC7 with mipmaps for the saved mod).</summary>
    public Task ConvertTextureData(byte[] rgba, int width, string output, int type, bool mipMaps) =>
        convertTextureData.InvokeFunc(rgba, width, output, type, mipMaps);

    /// <summary>Makes Penumbra load a mod folder that was created in its mod directory. 0 = success.</summary>
    public int AddMod(string folderName) => addMod.InvokeFunc(folderName);

    /// <summary>Makes Penumbra read a mod's files again. 0 = success.</summary>
    public int ReloadMod(string folderName) => reloadMod.InvokeFunc(folderName, string.Empty);

    public int SetEnabled(Guid collection, string dir, bool enabled) => trySetMod.InvokeFunc(collection, dir, string.Empty, enabled);

    public int SetPriority(Guid collection, string dir, int priority) => trySetModPriority.InvokeFunc(collection, dir, string.Empty, priority);

    /// <summary>The highest priority of an enabled mod in a collection (0 when none), leaving out <paramref name="except"/>.</summary>
    public int HighestPriority(Guid collection, string? except = null)
    {
        var (ec, dict) = allModSettings.InvokeFunc(collection, false, true, 0);
        var max = 0;
        if (ec == 0 && dict != null)
            foreach (var (dir, s) in dict)
                if (s.Item1 && !string.Equals(dir, except, StringComparison.OrdinalIgnoreCase))
                    max = Math.Max(max, s.Item2);
        return max;
    }
}
