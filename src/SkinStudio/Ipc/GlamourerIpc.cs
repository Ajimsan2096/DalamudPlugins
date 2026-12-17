using System;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;

namespace SkinStudio.Ipc;

/// <summary>
/// Glamourer's state events (Glamourer.Api IpcSubscribers/State.cs), only to know when your character's appearance
/// changed after the body was read (race, body, skin colour, face…): then the reading is out of date. Nothing is
/// called on Glamourer; if it is not installed, nothing happens.
/// </summary>
public sealed class GlamourerIpc : IDisposable
{
    // The label is "Penumbra.StateChangedWithType", not "Glamourer.…": Glamourer.Api's Label constant (used by both its
    // provider and its subscriber) is spelled that way.
    private const string StateChangedWithTypeLabel = "Penumbra.StateChangedWithType";

    private readonly ICallGateSubscriber<nint, int, object> stateChanged;

    /// <summary>The game object (address) whose appearance changed.</summary>
    public event Action<nint>? AppearanceChanged;

    public GlamourerIpc(IDalamudPluginInterface pi)
    {
        stateChanged = pi.GetIpcSubscriber<nint, int, object>(StateChangedWithTypeLabel);
        stateChanged.Subscribe(OnStateChanged);
    }

    public void Dispose() => stateChanged.Unsubscribe(OnStateChanged);

    /// <summary>
    /// StateChangeType (Glamourer.Api Enums/StateChangeType.cs): 0 Model, 1 EntireCustomize, 2 Customize,
    /// 7 Parameter (skin, lip, hair colours), 9 Design, 10 Reset. Gear, dyes and weapons don't change the skin.
    /// </summary>
    private void OnStateChanged(nint actor, int type)
    {
        if (type is 0 or 1 or 2 or 7 or 9 or 10)
            AppearanceChanged?.Invoke(actor);
    }
}
