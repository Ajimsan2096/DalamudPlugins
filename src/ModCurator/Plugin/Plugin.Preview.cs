using ModCurator.Windows;

namespace ModCurator;

public sealed partial class Plugin
{
    /// <summary>Shows every change of an action in the preview window before anything happens.</summary>
    public void ShowPreview(PreviewRequest request) => previewWindow.Show(request);
}
