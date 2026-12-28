using System;

namespace SkinStudio.Services;

internal static class Closing
{
    /// <summary>Does all the steps, also those after one that fails: what isn't closed stays in the game until it is restarted.</summary>
    public static void Each(params Action[] steps)
    {
        foreach (var step in steps)
            try
            {
                step();
            }
            catch (Exception ex)
            {
                DiagLog.Warning(ex, "Body Studio: a part of the plugin could not be closed");
            }
    }
}
