using System.Diagnostics;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using SolidGround.Revit.Diagnostics;

namespace SolidGround.Revit.Elements;

/// <summary>Offers optional viewing actions after the creation transaction is committed.</summary>
internal static class CreationCompletionPresenter
{
    // RevitAPIUI.xml (2027): TaskDialog.AddCommandLink, TaskDialogResult.CommandLink1/2/3,
    // UIDocument(Document), and UIDocument.ShowElements(ElementId), verified 2026-09-30.
    internal static void Show(Document document, ElementId terrainId, string body, string exportDirectory, Func<string, bool, IReadOnlyList<string>>? draw = null)
    {
        TaskDialog dialog = new("SolidGround")
        {
            MainInstruction = "SolidGround created the toposolid.",
            MainContent = body + Environment.NewLine + Environment.NewLine + "Save the model using Revit's Save command.",
            CommonButtons = TaskDialogCommonButtons.Close,
        };
        dialog.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, "Show terrain", "Frame the created terrain in the current view.");
        dialog.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, "Open export folder", "Open the folder containing this run's exports.");
        if (draw is not null)
        {
            dialog.AddCommandLink(TaskDialogCommandLinkId.CommandLink3, "Create site drawing",
                "Save terrain, dimensions and slope locally in Revit and 17 x 11 PDFs.");
            dialog.AddCommandLink(TaskDialogCommandLinkId.CommandLink4, "Create drawings with FEMA screening",
                "Send the parcel outline to the FEMA National Flood Hazard Layer for preliminary screening.");
        }
        TaskDialogResult action = dialog.Show();

        try
        {
            if ((action is TaskDialogResult.CommandLink3 or TaskDialogResult.CommandLink4) && draw is not null)
            {
                string directory = Path.Combine(exportDirectory, $"Site-{Guid.NewGuid():N}");
                var warnings = draw(directory, action == TaskDialogResult.CommandLink4);
                foreach (string warning in warnings) AddInLog.Warning(warning);
                string notice = warnings.Count == 0 ? "" : $"\nRevit reported {warnings.Count} warning(s). First: {warnings[0]}";
                TaskDialog.Show("SolidGround", $"Created Site.rvt and sheet PDFs in {directory}. Review the sheet before sharing." + notice);
            }
            else if (action == TaskDialogResult.CommandLink1)
            {
                new UIDocument(document).ShowElements(terrainId);
            }
            else if (action == TaskDialogResult.CommandLink2)
            {
                if (!Directory.Exists(exportDirectory))
                {
                    throw new DirectoryNotFoundException("The export folder is no longer available.");
                }

                using Process? process = Process.Start(new ProcessStartInfo(exportDirectory) { UseShellExecute = true });
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            // A viewing/file action cannot change the already committed creation outcome.
            AddInLog.Warning($"The model was created, but the requested completion action failed: {ex.GetType().Name}.");
            TaskDialog.Show("SolidGround", "The toposolid was created and remains in the model. " +
                ((action is TaskDialogResult.CommandLink3 or TaskDialogResult.CommandLink4)
                    ? "The site drawing could not be completed. Do not share partial files in the export folder."
                    : "The requested viewing action could not complete. Find the element by its ID or open the export folder through File Explorer."));
        }
    }
}
