using System;
using System.Text;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;

namespace ModCurator.Ipc;

/// <summary>Customize+'s public IPC (optional plugin): only reads the body profile a character has on.</summary>
public sealed class CustomizePlusIpc
{
    private readonly ICallGateSubscriber<ushort, (int, Guid?)> activeProfile;
    private readonly ICallGateSubscriber<Guid, (int, string?)> profileById;

    public CustomizePlusIpc(IDalamudPluginInterface pi)
    {
        activeProfile = pi.GetIpcSubscriber<ushort, (int, Guid?)>("CustomizePlus.Profile.GetActiveProfileIdOnCharacter");
        profileById = pi.GetIpcSubscriber<Guid, (int, string?)>("CustomizePlus.Profile.GetByUniqueId");
    }

    /// <summary>The active profile of a character as sync plugins send it (its JSON in base64), or empty: none, or no Customize+.</summary>
    public string Profile(ushort objectIndex)
    {
        try
        {
            if (!activeProfile.HasFunction)
                return string.Empty;
            var (ec, id) = activeProfile.InvokeFunc(objectIndex);
            if (ec != 0 || id is not { } profile)
                return string.Empty;
            var (ec2, json) = profileById.InvokeFunc(profile);
            return ec2 == 0 && !string.IsNullOrEmpty(json) ? Convert.ToBase64String(Encoding.UTF8.GetBytes(json)) : string.Empty;
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Customize+ did not give the active profile");
            return string.Empty;
        }
    }
}
