using System;
using System.Collections.Generic;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Newtonsoft.Json.Linq;

namespace ModCurator.Ipc;

/// <summary>
/// Glamourer's public IPC (labels and types copied from Glamourer.Api 2.8.3). Reads designs, opens them and, when the
/// installed Glamourer has it, updates names / tags / mod associations live (UpdateDesign). The wardrobe also applies
/// designs to a character, saves and restores its state, and deletes / re-adds designs.
/// </summary>
public sealed class GlamourerIpc : IDisposable
{
    private readonly ICallGateSubscriber<(int, int)> apiVersion;
    private readonly ICallGateSubscriber<Dictionary<Guid, (string, string, uint, bool)>> designList;
    private readonly ICallGateSubscriber<Guid, JObject?> designJObject;
    private readonly ICallGateSubscriber<Guid, object> openDesign;
    private readonly ICallGateSubscriber<bool?, int, object> openMainWindow;
    private readonly ICallGateSubscriber<Guid, string, ulong, int> updateDesign;
    private readonly ICallGateSubscriber<Guid, int, uint, ulong, int> applyDesign;
    private readonly ICallGateSubscriber<int, uint, (int, string?)> getStateBase64;
    private readonly ICallGateSubscriber<int, uint, (int, JObject?)> getState;
    private readonly ICallGateSubscriber<object, int, uint, ulong, int> applyState;
    private readonly ICallGateSubscriber<int, uint, ulong, int> revertToAutomation;
    private readonly ICallGateSubscriber<Guid, int> deleteDesign;
    private readonly ICallGateSubscriber<string, string, (int, Guid)> addDesign;
    private readonly ICallGateSubscriber<object> initialized;
    private readonly ICallGateSubscriber<object> disposed;

    public event Action? Changed;

    public GlamourerIpc(IDalamudPluginInterface pi)
    {
        apiVersion = pi.GetIpcSubscriber<(int, int)>("Glamourer.ApiVersion.V2");
        designList = pi.GetIpcSubscriber<Dictionary<Guid, (string, string, uint, bool)>>("Glamourer.GetDesignListExtended");
        designJObject = pi.GetIpcSubscriber<Guid, JObject?>("Glamourer.GetDesignJObject");
        openDesign = pi.GetIpcSubscriber<Guid, object>("Glamourer.OpenDesign");
        openMainWindow = pi.GetIpcSubscriber<bool?, int, object>("Glamourer.OpenMainWindow");
        updateDesign = pi.GetIpcSubscriber<Guid, string, ulong, int>("Glamourer.UpdateDesign");
        applyDesign = pi.GetIpcSubscriber<Guid, int, uint, ulong, int>("Glamourer.ApplyDesign");
        getStateBase64 = pi.GetIpcSubscriber<int, uint, (int, string?)>("Glamourer.GetStateBase64");
        getState = pi.GetIpcSubscriber<int, uint, (int, JObject?)>("Glamourer.GetState");
        applyState = pi.GetIpcSubscriber<object, int, uint, ulong, int>("Glamourer.ApplyState");
        revertToAutomation = pi.GetIpcSubscriber<int, uint, ulong, int>("Glamourer.RevertToAutomation.V2");
        deleteDesign = pi.GetIpcSubscriber<Guid, int>("Glamourer.DeleteDesign");
        addDesign = pi.GetIpcSubscriber<string, string, (int, Guid)>("Glamourer.AddDesign");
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

    /// <summary>How <see cref="Open"/> could show a design.</summary>
    public enum OpenResult
    {
        /// <summary>Glamourer opened with the design selected.</summary>
        Design,
        /// <summary>Glamourer opened on its Designs tab (this Glamourer can't select a design from other plugins).</summary>
        DesignsTab,
        /// <summary>Glamourer's window was toggled with its command.</summary>
        Command,
        Failed,
    }

    /// <summary>
    /// Opens a design in Glamourer: with the design selected when Glamourer offers it (Glamourer.OpenDesign), else
    /// on its Designs tab (Glamourer.OpenMainWindow), else with the /glamourer command.
    /// </summary>
    public OpenResult Open(Guid id)
    {
        try
        {
            openDesign.InvokeAction(id);
            return OpenResult.Design;
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning($"Glamourer.OpenDesign is not available ({ex.GetType().Name}: {ex.Message}); trying its main window.");
        }
        try
        {
            openMainWindow.InvokeAction(true, 3); // MainTabType.Designs
            return OpenResult.DesignsTab;
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning($"Glamourer.OpenMainWindow is not available ({ex.GetType().Name}: {ex.Message}); trying /glamourer.");
        }
        try
        {
            return Plugin.CommandManager.ProcessCommand("/glamourer") ? OpenResult.Command : OpenResult.Failed;
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Could not run /glamourer");
            return OpenResult.Failed;
        }
    }

    // Glamourer.Api.Enums.ApplyFlag
    public const ulong FlagOnce = 0x01;
    public const ulong FlagEquipment = 0x02;
    public const ulong FlagCustomization = 0x04;
    /// <summary>ApplyFlagEx.DesignDefault: apply once (manual, automation can override later), gear and appearance.</summary>
    public const ulong DesignDefault = FlagOnce | FlagEquipment | FlagCustomization;
    /// <summary>ApplyFlagEx.RevertDefault.</summary>
    public const ulong RevertDefault = FlagEquipment | FlagCustomization;

    /// <summary>Glamourer.Api.Enums.GlamourerApiEc as text for the user.</summary>
    public static string ErrorText(int ec) => ec switch
    {
        0 => Text.T("Done.", "Hecho."),
        1 => Text.T("Nothing to do.", "Nada que hacer."),
        2 => Text.T("Glamourer does not find the character.", "Glamourer no encuentra el personaje."),
        3 => Text.T("The character is not human.", "El personaje no es humano."),
        4 => Text.T("The design no longer exists.", "El diseño ya no existe."),
        6 => Text.T("The character is locked by another plugin.", "Otro plugin tiene bloqueado el personaje."),
        8 => Text.T("Glamourer could not read the data.", "Glamourer no pudo leer los datos."),
        9 => Text.T("The design is write-protected in Glamourer.", "El diseño está protegido contra escritura en Glamourer."),
        _ => Text.TF("Glamourer answered error {0}.", "Glamourer respondió el error {0}.", ec),
    };

    /// <summary>Applies a design (with its mod associations) to the object at that index. Returns the error code.</summary>
    public int ApplyDesign(Guid id, int objectIndex, ulong flags = DesignDefault) => applyDesign.InvokeFunc(id, objectIndex, 0u, flags);

    /// <summary>The current state of an object, as a base64 string Glamourer can apply again; null if none.</summary>
    public string? StateBase64(int objectIndex)
    {
        var (ec, data) = getStateBase64.InvokeFunc(objectIndex, 0u);
        return ec == 0 ? data : null;
    }

    /// <summary>The full current state of an object (same JSON layout as a design: Equipment, Customize…), or null.</summary>
    public JObject? State(int objectIndex)
    {
        var (ec, data) = getState.InvokeFunc(objectIndex, 0u);
        return ec == 0 ? data : null;
    }

    public int ApplyState(string base64, int objectIndex, ulong flags = DesignDefault) => applyState.InvokeFunc(base64, objectIndex, 0u, flags);

    /// <summary>Back to the game's own look plus automation (Glamourer's "revert to automation").</summary>
    public int RevertToAutomation(int objectIndex) => revertToAutomation.InvokeFunc(objectIndex, 0u, RevertDefault);

    public int Delete(Guid id) => deleteDesign.InvokeFunc(id);

    /// <summary>Creates a design from its JSON (or base64). A name with "/" puts it in that folder. Returns the error code and its id.</summary>
    public (int Ec, Guid Id) Add(string data, string name) => addDesign.InvokeFunc(data, name);
}
