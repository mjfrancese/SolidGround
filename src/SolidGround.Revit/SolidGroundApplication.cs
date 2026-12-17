using System.Windows.Media.Imaging;
using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.UI;
using Autodesk.Revit.DB;
using SolidGround.Revit.Elements;
using SolidGround.Revit.Commands;
using SolidGround.Revit.Diagnostics;
using SolidGround.Revit.Settings;

namespace SolidGround.Revit;

/// <summary>
/// Revit 2027 <see cref="IExternalApplication"/> entry point for SolidGround. Creates the dedicated
/// "SolidGround" ribbon tab (owner decision 8, 2026-09-20) and its one <see cref="CreateToposolidCommand"/>
/// button. Implements <see cref="IExternalApplication"/> directly, with no static <c>Instance</c>:
/// <see cref="CreateToposolidCommand"/> is entirely self-contained and never needs to reach back into this
/// class (conventions note section 1).
/// </summary>
/// <remarks>
/// Revit API members used here (namespace-qualified) were verified directly against the installed Revit
/// 2027 SDK (27.0.10.13) for this task, in addition to the citations already recorded by Issue #13's
/// verification note (docs/architecture/revit-2027-verification-and-host-design.md):
/// <see cref="IExternalApplication"/>, <see cref="UIControlledApplication"/>, and
/// <see cref="Result"/> (item 13); <see cref="ControlledApplication.CurrentUserAddinsLocation"/>
/// and <see cref="ControlledApplication.AllUsersAddinsLocation"/> (item 4);
/// <see cref="UIControlledApplication.CreateRibbonTab(string)"/>,
/// <see cref="UIControlledApplication.CreateRibbonPanel(string, string)"/>,
/// <see cref="RibbonPanel.AddItem(RibbonItemData)"/>, and <see cref="PushButtonData"/>'s constructor,
/// <c>ToolTip</c>, <c>LongDescription</c>, <c>Image</c>, and <c>LargeImage</c> members (item 7).
/// <c>Autodesk.Revit.Exceptions.ArgumentException</c> as the documented exception
/// <see cref="UIControlledApplication.CreateRibbonTab(string)"/> throws for a duplicate tab name is this
/// task's own direct reading of RevitAPIUI.xml's doc comments, not previously enumerated by Issue #13.
/// </remarks>
public sealed class SolidGroundApplication : IExternalApplication
{
    private const string TabName = "SolidGround";
    private const string PanelName = "SolidGround";
    private const string CommandName = "CreateToposolidCommand";
    private const string SettingsCommandName = "SettingsCommand";
    private const string SmallIconResourceName = "SolidGround.Revit.Resources.SolidGround.16.png";
    private const string LargeIconResourceName = "SolidGround.Revit.Resources.SolidGround.32.png";

    private const string ButtonToolTip =
        "Find a parcel and create a native Revit toposolid using live USGS elevation or a local raster.";

    private const string SettingsToolTip = "Set SolidGround terrain, source, export, and advanced preferences without modifying this Revit document.";

    private const string ButtonLongDescription =
        "Enter an address or coordinates, confirm the parcel, and create native Revit terrain. " +
        "Use Settings for elevation access, parcel sources, units, terrain extension, and export preferences. " +
        "SolidGround is a site-form tool, not a survey instrument.";

    public Result OnStartup(UIControlledApplication application)
    {
        AddInLog.Initialize();

        try
        {
            AddInLog.Info(BuildIdentity.Current.ToLogLine());
            LogAddinsLocations(application);
            CreateRibbon(application);
            var updater = new SiteUpdater(application.ActiveAddInId);
            UpdaterRegistry.RegisterUpdater(updater, true);
            UpdaterRegistry.AddTrigger(updater.GetUpdaterId(),
                new ElementClassFilter(typeof(Toposolid)),
                Element.GetChangeTypeGeometry());
            UpdaterRegistry.AddTrigger(updater.GetUpdaterId(),
                new ElementMulticlassFilter(new List<Type> { typeof(PropertyLine), typeof(Sketch) }),
                Element.GetChangeTypeAny());

            return Result.Succeeded;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            AddInLog.Error("SolidGroundApplication.OnStartup failed; the SolidGround ribbon may be missing or incomplete.", ex);
            return Result.Failed;
        }
    }

    public Result OnShutdown(UIControlledApplication application)
    {
        UpdaterRegistry.UnregisterUpdater(new SiteUpdater(application.ActiveAddInId).GetUpdaterId());
        SessionApiKeyOverrides.ClearAll();
        AddInLog.Shutdown();
        return Result.Succeeded;
    }

    /// <summary>
    /// Logs, but never hardcodes, both add-ins locations (AGENTS.md "Revit 2027 rules"). A failure here is
    /// swallowed and logged as a warning only: it must never turn a working ribbon into a reported startup
    /// failure.
    /// </summary>
    private static void LogAddinsLocations(UIControlledApplication application)
    {
        try
        {
            ControlledApplication controlled = application.ControlledApplication;
            AddInLog.Info($"CurrentUserAddinsLocation: {controlled.CurrentUserAddinsLocation}");
            AddInLog.Info($"AllUsersAddinsLocation: {controlled.AllUsersAddinsLocation}");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            AddInLog.Warning($"Could not read one or both add-ins locations: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static void CreateRibbon(UIControlledApplication application)
    {
        try
        {
            application.CreateRibbonTab(TabName);
        }
        catch (Autodesk.Revit.Exceptions.ArgumentException)
        {
            // RevitAPIUI.xml documents this exact exception for "the tab name duplicates the name of
            // another tab in the Revit UI" -- for example, a repeated OnStartup within the same session
            // during isolated-context testing. Reuse the existing tab rather than failing startup.
            AddInLog.Info($"Ribbon tab '{TabName}' already exists; reusing it.");
        }

        RibbonPanel panel = application.CreateRibbonPanel(TabName, PanelName);
        string assemblyPath = typeof(SolidGroundApplication).Assembly.Location;

        PushButtonData buttonData = new(
            CommandName,
            "Create\nToposolid",
            assemblyPath,
            typeof(CreateToposolidCommand).FullName!)
        {
            ToolTip = ButtonToolTip,
            LongDescription = ButtonLongDescription,
            Image = LoadIcon(SmallIconResourceName),
            LargeImage = LoadIcon(LargeIconResourceName),
        };

        panel.AddItem(buttonData);
        PushButtonData settingsButton = new(
            SettingsCommandName,
            "Settings",
            assemblyPath,
            typeof(SettingsCommand).FullName!)
        {
            ToolTip = SettingsToolTip,
            LongDescription = "Choose terrain preferences, configure an elevation or parcel source, and manage keys for this Revit session. Save settings to use these preferences on future runs.",
            Image = LoadIcon(SmallIconResourceName),
            LargeImage = LoadIcon(LargeIconResourceName),
        };
        panel.AddItem(settingsButton);
    }

    /// <summary>
    /// Loads one of the two embedded ribbon icon PNGs. Non-fatal by contract: a missing or corrupt
    /// resource logs a warning and returns null, which degrades the button to text-only rather than
    /// failing ribbon creation (conventions note section 4, matching a related internal project's own
    /// ribbon-icon-loading contract). <see cref="BitmapCacheOption.OnLoad"/> forces the complete decode while
    /// the manifest-resource stream is still open; the frame is then frozen so it is safe to hand to the
    /// ribbon across threads.
    /// </summary>
    private static BitmapFrame? LoadIcon(string logicalResourceName)
    {
        try
        {
            using Stream? stream = typeof(SolidGroundApplication).Assembly.GetManifestResourceStream(logicalResourceName);
            if (stream is null)
            {
                AddInLog.Warning($"Embedded ribbon icon '{logicalResourceName}' was not found; that button will render without it.");
                return null;
            }

            BitmapFrame frame = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            if (frame.CanFreeze)
            {
                frame.Freeze();
            }

            return frame;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            AddInLog.Warning($"Could not decode ribbon icon '{logicalResourceName}': {ex.GetType().Name}: {ex.Message}. That button will render without it.");
            return null;
        }
    }
}
