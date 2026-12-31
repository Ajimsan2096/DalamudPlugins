using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;

namespace ModCurator.Ipc;

/// <summary>
/// Penumbra's public IPC (labels and types copied from Penumbra.Api 5.19). Mostly reads; the changes (moving or
/// renaming a mod in the list, disabling a mod in a collection, reloading a mod after fixing its textures, texture
/// conversion) only happen when the user applies them by hand.
/// Every call must run on the framework thread.
/// </summary>
public sealed class PenumbraIpc : IDisposable
{
    public const byte CollectionYourself = 0;
    public const byte CollectionDefault = 224;
    public const byte CollectionInterface = 225;
    public const byte CollectionCurrent = 226;
    public const int TabMods = 1;

    // Penumbra.Api.Enums.TextureType
    public const int TexRgbaTex = 3;
    public const int TexRgbaDds = 4;
    public const int TexBc3Tex = 5;
    public const int TexBc7Tex = 7;

    private readonly ICallGateSubscriber<(int, int)> apiVersion;
    private readonly ICallGateSubscriber<string> modDirectory;
    private readonly ICallGateSubscriber<Dictionary<string, string>> modList;
    private readonly ICallGateSubscriber<string, string, (int, string, bool, bool)> getModPath;
    private readonly ICallGateSubscriber<string, string, string, int> setModPath;
    private readonly ICallGateSubscriber<Dictionary<Guid, string>> collections;
    private readonly ICallGateSubscriber<Guid, bool, bool, int, (int, Dictionary<string, (bool, int, Dictionary<string, List<string>>, bool, bool)>?)> allModSettings;
    private readonly ICallGateSubscriber<byte, (Guid, string)?> getCollection;
    private readonly ICallGateSubscriber<int, (bool, bool, (Guid, string))> collectionForObject;
    private readonly ICallGateSubscriber<int, Guid?, bool, bool, (int, (Guid, string)?)> setCollectionForObject;
    private readonly ICallGateSubscriber<int, string, string, int> openMainWindow;
    private readonly ICallGateSubscriber<Guid, string, string, bool, int> trySetMod;
    private readonly ICallGateSubscriber<string, string, int> reloadMod;
    private readonly ICallGateSubscriber<int, object> redrawAll;
    private readonly ICallGateSubscriber<string, string, int, bool, Task> convertTextureFile;
    private readonly ICallGateSubscriber<byte[], int, string, int, bool, Task> convertTextureData;

    private readonly ICallGateSubscriber<string, string, (int, Guid)> createTempCollection;
    private readonly ICallGateSubscriber<Guid, int> deleteTempCollection;
    private readonly ICallGateSubscriber<Guid, int, bool, int> assignTempCollection;
    private readonly ICallGateSubscriber<Guid, string, string, (bool, bool, int, IReadOnlyDictionary<string, IReadOnlyList<string>>), string, int, int> setTempModSettings;
    private readonly ICallGateSubscriber<Guid, string, string, int, int> removeTempModSettings;
    private readonly ICallGateSubscriber<int, int, object> redrawObject;
    private readonly ICallGateSubscriber<ushort[], Dictionary<string, HashSet<string>>?[]> resourcePaths;
    private readonly ICallGateSubscriber<string> playerMeta;
    private readonly ICallGateSubscriber<nint, string, string, object> pathResolved;
    private readonly ICallGateSubscriber<string, object> modAdded;
    private readonly ICallGateSubscriber<string, object> modDeleted;
    private readonly ICallGateSubscriber<string, string, object> modMoved;
    private readonly ICallGateSubscriber<int, Guid, string, bool, object> settingChanged;
    private readonly ICallGateSubscriber<string, bool, object> directoryChanged;
    private readonly ICallGateSubscriber<object> initialized;
    private readonly ICallGateSubscriber<object> disposed;

    /// <summary>Something changed in Penumbra that can change the analysis.</summary>
    public event Action? Changed;
    /// <summary>A mod was installed or created (its directory name).</summary>
    public event Action<string>? ModAdded;

    /// <summary>
    /// A game object loads a file: its address, the game path and the actual file. Very frequent, and it can come from
    /// another thread: subscribe only while needed.
    /// </summary>
    public event Action<nint, string, string>? PathResolved
    {
        add => pathResolved.Subscribe(value!);
        remove => pathResolved.Unsubscribe(value!);
    }

    public PenumbraIpc(IDalamudPluginInterface pi)
    {
        apiVersion = pi.GetIpcSubscriber<(int, int)>("Penumbra.ApiVersion.V5");
        modDirectory = pi.GetIpcSubscriber<string>("Penumbra.GetModDirectory");
        modList = pi.GetIpcSubscriber<Dictionary<string, string>>("Penumbra.GetModList");
        getModPath = pi.GetIpcSubscriber<string, string, (int, string, bool, bool)>("Penumbra.GetModPath.V5");
        setModPath = pi.GetIpcSubscriber<string, string, string, int>("Penumbra.SetModPath.V5");
        collections = pi.GetIpcSubscriber<Dictionary<Guid, string>>("Penumbra.GetCollections.V5");
        allModSettings = pi.GetIpcSubscriber<Guid, bool, bool, int, (int, Dictionary<string, (bool, int, Dictionary<string, List<string>>, bool, bool)>?)>("Penumbra.GetAllModSettings");
        getCollection = pi.GetIpcSubscriber<byte, (Guid, string)?>("Penumbra.GetCollection");
        collectionForObject = pi.GetIpcSubscriber<int, (bool, bool, (Guid, string))>("Penumbra.GetCollectionForObject.V5");
        setCollectionForObject = pi.GetIpcSubscriber<int, Guid?, bool, bool, (int, (Guid, string)?)>("Penumbra.SetCollectionForObject.V5");
        openMainWindow = pi.GetIpcSubscriber<int, string, string, int>("Penumbra.OpenMainWindow.V5");
        trySetMod = pi.GetIpcSubscriber<Guid, string, string, bool, int>("Penumbra.TrySetMod.V5");
        reloadMod = pi.GetIpcSubscriber<string, string, int>("Penumbra.ReloadMod.V5");
        redrawAll = pi.GetIpcSubscriber<int, object>("Penumbra.RedrawAll.V5");
        convertTextureFile = pi.GetIpcSubscriber<string, string, int, bool, Task>("Penumbra.ConvertTextureFile");
        convertTextureData = pi.GetIpcSubscriber<byte[], int, string, int, bool, Task>("Penumbra.ConvertTextureData");

        createTempCollection = pi.GetIpcSubscriber<string, string, (int, Guid)>("Penumbra.CreateTemporaryCollection.V6");
        deleteTempCollection = pi.GetIpcSubscriber<Guid, int>("Penumbra.DeleteTemporaryCollection.V5");
        assignTempCollection = pi.GetIpcSubscriber<Guid, int, bool, int>("Penumbra.AssignTemporaryCollection.V5");
        setTempModSettings = pi.GetIpcSubscriber<Guid, string, string, (bool, bool, int, IReadOnlyDictionary<string, IReadOnlyList<string>>), string, int, int>(
            "Penumbra.SetTemporaryModSettings.V5");
        removeTempModSettings = pi.GetIpcSubscriber<Guid, string, string, int, int>("Penumbra.RemoveTemporaryModSettings.V5");
        redrawObject = pi.GetIpcSubscriber<int, int, object>("Penumbra.RedrawObject.V5");
        resourcePaths = pi.GetIpcSubscriber<ushort[], Dictionary<string, HashSet<string>>?[]>("Penumbra.GetGameObjectResourcePaths.V5");
        playerMeta = pi.GetIpcSubscriber<string>("Penumbra.GetPlayerMetaManipulations");
        pathResolved = pi.GetIpcSubscriber<nint, string, string, object>("Penumbra.GameObjectResourcePathResolved");
        modAdded = pi.GetIpcSubscriber<string, object>("Penumbra.ModAdded");
        modDeleted = pi.GetIpcSubscriber<string, object>("Penumbra.ModDeleted");
        modMoved = pi.GetIpcSubscriber<string, string, object>("Penumbra.ModMoved");
        settingChanged = pi.GetIpcSubscriber<int, Guid, string, bool, object>("Penumbra.ModSettingChanged.V5");
        directoryChanged = pi.GetIpcSubscriber<string, bool, object>("Penumbra.ModDirectoryChanged");
        initialized = pi.GetIpcSubscriber<object>("Penumbra.Initialized");
        disposed = pi.GetIpcSubscriber<object>("Penumbra.Disposed");

        modAdded.Subscribe(OnModAdded);
        modDeleted.Subscribe(OnModString);
        modMoved.Subscribe(OnModMoved);
        settingChanged.Subscribe(OnSettingChanged);
        directoryChanged.Subscribe(OnDirectoryChanged);
        initialized.Subscribe(OnStateChanged);
        disposed.Subscribe(OnStateChanged);
    }

    public void Dispose()
    {
        modAdded.Unsubscribe(OnModAdded);
        modDeleted.Unsubscribe(OnModString);
        modMoved.Unsubscribe(OnModMoved);
        settingChanged.Unsubscribe(OnSettingChanged);
        directoryChanged.Unsubscribe(OnDirectoryChanged);
        initialized.Unsubscribe(OnStateChanged);
        disposed.Unsubscribe(OnStateChanged);
    }

    private void OnModAdded(string dir)
    {
        ModAdded?.Invoke(dir);
        Changed?.Invoke();
    }

    private void OnModString(string _) => Changed?.Invoke();
    private void OnModMoved(string a, string b) => Changed?.Invoke();
    private void OnDirectoryChanged(string a, bool b) => Changed?.Invoke();
    private void OnStateChanged() => Changed?.Invoke();

    // ModSettingChange (Penumbra.Api Enums/ModSettingChange.cs): 6 = TemporaryMod, 7 = Edited, 8 = TemporarySetting. Temporary changes (made by other plugins, e.g.
    // sync or Glamourer) are not part of the user's organisation, so they don't trigger a new analysis.
    private void OnSettingChanged(int type, Guid collection, string mod, bool inherited)
    {
        if (type is 6 or 8)
            return;
        Changed?.Invoke();
    }

    /// <summary>API version, or null when Penumbra is not loaded or too old.</summary>
    public (int Breaking, int Features)? Version()
    {
        try
        {
            var v = apiVersion.InvokeFunc();
            return v.Item1 == 5 ? v : null;
        }
        catch
        {
            return null;
        }
    }

    public string ModDirectory() => modDirectory.InvokeFunc();

    /// <summary>
    /// Files a game object (0 = your character) uses right now: each actual file (a path on disk for modded files, a
    /// game path otherwise) with the game paths it replaces. Null when the object is not there.
    /// </summary>
    public Dictionary<string, HashSet<string>>? ResourcePaths(ushort objectIndex) =>
        resourcePaths.InvokeFunc(new[] { objectIndex }) is { Length: > 0 } r ? r[0] : null;

    /// <summary>The meta changes (sizes, visibility…) of the collection your character uses, as Penumbra's own text.</summary>
    public string PlayerMetaManipulations() => playerMeta.InvokeFunc();

    public Dictionary<string, string> ModList() => modList.InvokeFunc();

    /// <summary>Full sort-order path ("Folder/Sub/Name"), or null if the mod is missing.</summary>
    public string? ModPath(string dir, string name)
    {
        var (ec, path, _, _) = getModPath.InvokeFunc(dir, name);
        return ec == 0 ? path : null;
    }

    /// <summary>Moves a mod in Penumbra's mod list. Returns Penumbra's error code (0 = success).</summary>
    public int SetModPath(string dir, string name, string newPath) => setModPath.InvokeFunc(dir, name, newPath);

    public Dictionary<Guid, string> Collections() => collections.InvokeFunc();

    /// <summary>Effective settings (inheritance applied, temporary settings ignored) of every mod with settings in a collection.</summary>
    public Dictionary<string, ModSetting> Settings(Guid collection)
    {
        var result = new Dictionary<string, ModSetting>(StringComparer.OrdinalIgnoreCase);
        var (ec, dict) = allModSettings.InvokeFunc(collection, false, true, 0);
        if (ec != 0 || dict == null)
            return result;
        foreach (var (dir, s) in dict)
            result[dir] = new ModSetting(s.Item1, s.Item2, s.Item3, s.Item4);
        return result;
    }

    public (Guid Id, string Name)? Assigned(byte type)
    {
        var c = getCollection.InvokeFunc(type);
        return c is { } v && v.Item1 != Guid.Empty ? v : null;
    }

    public (Guid Id, string Name)? ForObject(int index)
    {
        var (valid, _, coll) = collectionForObject.InvokeFunc(index);
        return valid ? coll : null;
    }

    /// <summary>
    /// Assigns a collection to the character at that index (its individual assignment in Penumbra, saved): null removes
    /// the assignment. Returns Penumbra's error code (0 = success, 1 = nothing changed) and the assignment it had
    /// before (null: none).
    /// </summary>
    public (int Ec, (Guid Id, string Name)? Old) SetCollectionForObject(int index, Guid? collection) =>
        setCollectionForObject.InvokeFunc(index, collection, true, true);

    public void OpenMod(string dir, string name)
    {
        try { openMainWindow.InvokeFunc(TabMods, dir, name); }
        catch (Exception ex) { Plugin.Log.Debug(ex, "Penumbra.OpenMainWindow failed"); }
    }

    /// <summary>Enables or disables a mod in a collection. Returns Penumbra's error code (0 = success, 1 = nothing changed).</summary>
    public int SetEnabled(Guid collection, string dir, string name, bool enabled) => trySetMod.InvokeFunc(collection, dir, name, enabled);

    /// <summary>Makes Penumbra read a mod's files again (after its textures were changed on disk).</summary>
    public int ReloadMod(string dir, string name) => reloadMod.InvokeFunc(dir, name);

    public void RedrawAll()
    {
        try { redrawAll.InvokeAction(0); }
        catch (Exception ex) { Plugin.Log.Debug(ex, "Penumbra.RedrawAll failed"); }
    }

    /// <summary>Converts a texture file (.tex/.dds/.png) to another format with Penumbra's texture tools.</summary>
    public Task ConvertTextureFile(string input, string output, int type, bool mipMaps) => convertTextureFile.InvokeFunc(input, output, type, mipMaps);

    /// <summary>Writes RGBA32 pixels (R, G, B, A bytes) as a texture file with Penumbra's texture tools.</summary>
    public Task ConvertTextureData(byte[] rgba, int width, string output, int type, bool mipMaps) => convertTextureData.InvokeFunc(rgba, width, output, type, mipMaps);

    // ------------------------------------------------------------------ temporary collections (studio)

    /// <summary>Creates a temporary collection (lives until deleted or Penumbra restarts). Returns the error code and its id.</summary>
    public (int Ec, Guid Id) CreateTemporaryCollection(string identity, string name) => createTempCollection.InvokeFunc(identity, name);

    public int DeleteTemporaryCollection(Guid id) => deleteTempCollection.InvokeFunc(id);

    /// <summary>Makes the object at that index use a temporary collection.</summary>
    public int AssignTemporaryCollection(Guid id, int objectIndex) => assignTempCollection.InvokeFunc(id, objectIndex, true);

    /// <summary>Sets a mod's settings in a collection for now (not saved), locked with a key.</summary>
    public int SetTemporaryModSettings(Guid collection, string dir, bool enabled, int priority, Dictionary<string, List<string>> options, int key)
    {
        var settings = options.ToDictionary(o => o.Key, o => (IReadOnlyList<string>)o.Value);
        return setTempModSettings.InvokeFunc(collection, dir, string.Empty, (false, enabled, priority, settings), "Mod Curator", key);
    }

    public int RemoveTemporaryModSettings(Guid collection, string dir, int key) => removeTempModSettings.InvokeFunc(collection, dir, string.Empty, key);

    public void RedrawObject(int objectIndex) => redrawObject.InvokeAction(objectIndex, 0);
}
