using System;
using System.Collections.Generic;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Newtonsoft.Json.Linq;

namespace ModCurator.Ipc;

/// <summary>
/// Glamourer's public IPC (labels and types copied from Glamourer.Api 2.8.3). Reads designs, opens them and, when the
/// installed Glamourer has it, updates names / tags / mod associations live (UpdateDesign).
/// </summary>
public sealed class GlamourerIpc : IDisposable
{
    private readonly ICallGateSubscriber<(int, int)> apiVersion;
    private readonly ICallGateSubscriber<Dictionary<Guid, (string, string, uint, bool)>> designList;
    private readonly ICallGateSubscriber<Guid, JObject?> designJObject;
    private readonly ICallGateSubscriber<Guid, object> openDesign;
    private readonly ICallGateSubscriber<Guid, string, ulong, int> updateDesign;
    private readonly ICallGateSubscriber<object> initialized;
    private readonly ICallGateSubscriber<object> disposed;

    public event Action? Changed;

    public GlamourerIpc(IDalamudPluginInterface pi)
    {
        apiVersion = pi.GetIpcSubscriber<(int, int)>("Glamourer.ApiVersion.V2");
        designList = pi.GetIpcSubscriber<Dictionary<Guid, (string, string, uint, bool)>>("Glamourer.GetDesignListExtended");
        designJObject = pi.GetIpcSubscriber<Guid, JObject?>("Glamourer.GetDesignJObject");
        openDesign = pi.GetIpcSubscriber<Guid, object>("Glamourer.OpenDesign");
        updateDesign = pi.GetIpcSubscriber<Guid, string, ulong, int>("Glamourer.UpdateDesign");
        initialized = pi.GetIpcSubscriber<object>("Glamourer.Initialized");
        disposed = pi.GetIpcSubscriber<object>("Glamourer.Disposed");
        initialized.Subscribe(OnChanged);
        disposed.Subscribe(OnChanged);
    }

    public void Dispose()
    {
        initialized.Unsubscribe(OnChanged);
        disposed.Unsubscribe(OnChanged);
    }

    private void OnChanged() => Changed?.Invoke();

    public (int Major, int Minor)? Version()
    {
        try
        {
            var v = apiVersion.InvokeFunc();
            return v.Item1 >= 1 ? v : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Every design: id, display name and full folder path ("Folder/Sub/Name").</summary>
    public Dictionary<Guid, (string Name, string FullPath)> Designs()
    {
        var result = new Dictionary<Guid, (string, string)>();
        foreach (var (id, d) in designList.InvokeFunc())
            result[id] = (d.Item1, d.Item2);
        return result;
    }

    /// <summary>Full design data, the same JSON Glamourer saves. Null if the design no longer exists.</summary>
    public JObject? Design(Guid id) => designJObject.InvokeFunc(id);

    /// <summary>Update flags (Glamourer.Api DesignUpdateFlag): each bit skips one section; these keep only one section.</summary>
    public const ulong OnlyMetadata = ~(1ul << 11);
    public const ulong OnlyMods = ~(1ul << 9);

    /// <summary>
    /// True when this Glamourer can change designs live (Glamourer.UpdateDesign, newer versions): names, tags and mod
    /// associations without closing it. Folders still need it closed.
    /// </summary>
    public bool CanUpdate
    {
        get
        {
            try { return updateDesign.HasFunction; }
            catch (Exception) { return false; }
        }
    }

    /// <summary>Updates a design from its full JSON, only the sections the flags leave on. Returns Glamourer's error code (0 = success).</summary>
    public int Update(Guid id, string json, ulong flags) => updateDesign.InvokeFunc(id, json, flags);

    public void Open(Guid id)
    {
        try { openDesign.InvokeAction(id); }
        catch (Exception ex) { Plugin.Log.Debug(ex, "Glamourer.OpenDesign failed"); }
    }
}
