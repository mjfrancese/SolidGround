using System.Text;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;
using SolidGround.Core.Aois;
using SolidGround.Core.Configuration;
using SolidGround.Core.Metadata;
using SolidGround.Core.Processing;
using SolidGround.Core.Simplification;
using SolidGround.Core.Sources;
using SolidGround.Core.Sources.OpenTopography;
using SolidGround.Core.Units;
using SolidGround.Revit.Dialog;
using SolidGround.Revit.Settings;

namespace SolidGround.Revit.Tests;

/// <summary>Behaviors fixed for 0.2.1 after the 0.2.0 Revit runtime pass.</summary>
[Collection(SessionApiKeyOverrideTestGroup.Name)]
public sealed class DialogPlainLanguageTests
{
    private static readonly HorizontalReference Wgs84 = new("EPSG:4326", "WGS 84", HorizontalReferenceKind.Geographic, HorizontalUnit.DecimalDegrees, HorizontalAxisOrder.LongitudeLatitude);

    [Fact]
    public void EveryChoiceTheDialogsOfferHasAPlainEnglishLabelRatherThanItsMemberName()
    {
        object[] choices =
        [
            .. Enum.GetValues<LocationEntryMode>().Cast<object>(),
            .. Enum.GetValues<TerrainAcquisitionMode>().Cast<object>(),
            LengthUnit.UsSurveyFoot, LengthUnit.InternationalFoot, LengthUnit.Meter,
            .. Enum.GetValues<DistanceDisplayFormat>().Cast<object>(),
            .. Enum.GetValues<SimplificationMethod>().Cast<object>(),
            .. Enum.GetValues<LocalOriginKind>().Cast<object>(),
            AddressGeocoderProvider.Census,
        ];

        foreach (object choice in choices)
        {
            Assert.NotEqual(choice.ToString(), DialogDisplayText.Describe(choice));
        }

        Assert.Equal("Bounding box", DialogDisplayText.Describe(LocationEntryMode.BoundingBox));
        Assert.Equal("Local polygon (GeoJSON or WKT)", DialogDisplayText.Describe(LocationEntryMode.LocalGeometry));
        Assert.Equal("Local raster (.asc)", DialogDisplayText.Describe(TerrainAcquisitionMode.Process));
    }

    [Fact]
    public void ReviewSummaryUsesPlainLabels()
    {
        StaTestHost.Run(() =>
        {
            RevitSettings settings = UiSettingsStore.CreateDefault();
            SolidGroundDialogViewModel model = new(SolidGroundDialogBindingTests.CreateViewModelInputs() with { Settings = settings });

            Assert.Equal("Live USGS 1 m · 15,000 points · U.S. survey foot", model.SettingsSummary);
        });
    }

    [Fact]
    public void ListAndComboItemsAreNamedByTheirVisibleTextNotARecordDump()
    {
        StaTestHost.Run(() =>
        {
            Window window = new() { Width = 400, Height = 400 };
            DialogControlStyles.Apply(window, WpfTestSupport.CreatePalette());
            ListBox locations = new() { ItemsSource = new[] { new AddressGeocodeCandidate(40d, -100d, "Synthetic matched address", "Synthetic attribution") }, DisplayMemberPath = nameof(AddressGeocodeCandidate.MatchedAddress) };
            ListBox parcels = new() { ItemsSource = new[] { SyntheticParcel(0d), SyntheticParcel(12d) } };
            ComboBox levels = new() { ItemsSource = new[] { new NamedElevationCandidate(1, "Synthetic level", 0d) }, DisplayMemberPath = "Name", SelectedIndex = 0 };
            ComboBox modes = new() { ItemsSource = Enum.GetValues<LocationEntryMode>(), ItemTemplate = DialogDisplayText.ItemTemplate(), SelectedIndex = 0 };
            window.Content = new StackPanel { Children = { locations, parcels, levels, modes } };
            window.Show();
            try
            {
                levels.IsDropDownOpen = true;
                window.UpdateLayout();
                Assert.Equal(["Synthetic matched address"], ItemNames(locations));
                Assert.Equal(["Parcel synthetic-parcel, contains the location", "Parcel synthetic-parcel, nearby"], ItemNames(parcels));
                Assert.Equal(["Synthetic level"], ItemNames(levels));
                levels.IsDropDownOpen = false;
                modes.IsDropDownOpen = true;
                window.UpdateLayout();
                Assert.Equal(["Street address", "Latitude and longitude", "Bounding box", "Point and radius", "Local polygon (GeoJSON or WKT)"], ItemNames(modes));
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void TheParcelOnlyTaxMapDisclaimerAppearsOnlyForAParcel()
    {
        StaTestHost.Run(() =>
        {
            SolidGroundDialogViewModel parcel = SolidGroundDialogBindingTests.CreateViewModel();
            Assert.Equal(ParcelBoundaryCandidate.NotASurveyDisclaimer, parcel.AccuracyDisclaimer);

            SolidGroundDialogViewModel box = SolidGroundDialogBindingTests.CreateViewModel();
            box.EntryMode = LocationEntryMode.BoundingBox;
            (box.WestText, box.SouthText, box.EastText, box.NorthText) = ("-93.6045", "41.5905", "-93.6031", "41.5919");
            box.FindCommand.Execute(null);
            Assert.Equal(SolidGroundDialogStep.Review, box.CurrentStep);
            Assert.Equal(string.Empty, box.AccuracyDisclaimer);

            SolidGroundDialogViewModel polygon = SolidGroundDialogBindingTests.CreateViewModel();
            polygon.EntryMode = LocationEntryMode.LocalGeometry;
            polygon.LocalGeometryText = "POLYGON ((-93.6040 41.5910, -93.6036 41.5910, -93.6036 41.5914, -93.6040 41.5914, -93.6040 41.5910))";
            polygon.FindCommand.Execute(null);
            Assert.Equal(SolidGroundDialogStep.Review, polygon.CurrentStep);
            Assert.Equal(SolidGroundDialogViewModel.LocalPolygonDisclaimer, polygon.AccuracyDisclaimer);
            Assert.DoesNotContain("cadastral", polygon.AccuracyDisclaimer, StringComparison.OrdinalIgnoreCase);
        });
    }

    [Fact]
    public void BackFromAnAreaReviewReturnsToTheLocationStepNotAnEmptyParcelStep()
    {
        StaTestHost.Run(() =>
        {
            SolidGroundDialogViewModel box = SolidGroundDialogBindingTests.CreateViewModel();
            box.EntryMode = LocationEntryMode.BoundingBox;
            (box.WestText, box.SouthText, box.EastText, box.NorthText) = ("-93.6045", "41.5905", "-93.6031", "41.5919");
            box.FindCommand.Execute(null);
            Assert.Equal(SolidGroundDialogStep.Review, box.CurrentStep);

            box.BackCommand.Execute(null);

            Assert.Equal(SolidGroundDialogStep.Location, box.CurrentStep);
            Assert.Equal(LocationEntryMode.BoundingBox, box.EntryMode);
            Assert.Equal("-93.6045", box.WestText);
            box.FindCommand.Execute(null);
            Assert.Equal(SolidGroundDialogStep.Review, box.CurrentStep);
            Assert.Equal(string.Empty, box.AccuracyDisclaimer);
        });
    }

    [Fact]
    public void AContainingParcelSaysSoInsteadOfAZeroNearbyDistance()
    {
        StaTestHost.Run(() =>
        {
            SolidGroundDialogViewModel model = SolidGroundDialogBindingTests.CreateViewModel();

            Assert.Equal("Contains the resolved location", model.ParcelProximity(0d));
            string nearby = model.ParcelProximity(12d);
            Assert.StartsWith("Nearby distance: ", nearby, StringComparison.Ordinal);
            Assert.Equal("Nearby distance: " + model.ParcelDistance(12d), nearby);
        });
    }

    [Fact]
    public void OtherAreaTextSaysAPolygonCreatesAPropertyLine()
    {
        StaTestHost.Run(() =>
        {
            SolidGroundDialogViewModel model = SolidGroundDialogBindingTests.CreateViewModel();
            model.EntryMode = LocationEntryMode.LocalGeometry;
            SolidGroundDialog dialog = new(model, WpfTestSupport.CreatePalette());
            dialog.Show();
            try
            {
                dialog.UpdateLayout();
                string[] texts = Descendants<TextBlock>(dialog).Select(text => text.Text).ToArray();
                Assert.Contains(texts, text => text.Contains("A local polygon is used as the legal boundary and creates a property line.", StringComparison.Ordinal));
                Assert.DoesNotContain(texts, text => text.Contains("This does not create a property line", StringComparison.Ordinal));
            }
            finally
            {
                dialog.Close();
            }
        });
    }

    [Fact]
    public void TheCurrentStepIsReadAsItsOwnText()
    {
        StaTestHost.Run(() =>
        {
            SolidGroundDialog dialog = new(SolidGroundDialogBindingTests.CreateViewModel(), WpfTestSupport.CreatePalette());
            dialog.Show();
            try
            {
                dialog.UpdateLayout();
                TextBlock stage = Descendants<TextBlock>(dialog).Single(text => text.Text == "Location, step 1 of 3");
                Assert.Equal("Location, step 1 of 3", UIElementAutomationPeer.CreatePeerForElement(stage)!.GetName());
            }
            finally
            {
                dialog.Close();
            }
        });
    }

    [Fact]
    public void SettingsWithAUtf8ByteOrderMarkLoadForReapply()
    {
        string directory = Path.Combine(Path.GetTempPath(), "SolidGround-BomTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            string path = Path.Combine(directory, "settings.json");
            RevitSettings settings = UiSettingsStore.CreateDefault();
            _ = UiSettingsStore.Save(new UiSettingsDraft(settings, SettingsFileVersion.Missing, path), settings);
            // Windows PowerShell 5.1's Set-Content -Encoding UTF8 writes this byte-order mark.
            File.WriteAllBytes(path, [.. Encoding.UTF8.GetPreamble(), .. File.ReadAllBytes(path)]);

            Assert.True(UiSettingsStore.TryLoad(path, out UiSettingsDraft? loaded, out string? error), error);
            Assert.Equal(15_000, loaded!.Settings.Request.Simplification.PointBudget);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void ARejectedSessionKeyIsDescribedAsTheSessionKeyNotTheEnvironmentVariable()
    {
        try
        {
            SessionApiKeyOverrides.UseOpenTopography("synthetic-session-key");
            OpenTopographyApiKey key = SessionApiKeyOverrides.OpenTopographyProvider().GetApiKey()!;
            Assert.Equal(OpenTopographyApiKeyOrigin.SessionOverride, key.Origin);
        }
        finally
        {
            SessionApiKeyOverrides.ClearOpenTopography();
        }
    }

    private static ParcelProximityCandidate SyntheticParcel(double distanceMeters) => new(
        new ParcelBoundaryCandidate(
            ParcelGeometryParser.Parse(ParcelGeometryFormat.Wkt, "POLYGON ((-93.6040 41.5910, -93.6036 41.5910, -93.6036 41.5914, -93.6040 41.5914, -93.6040 41.5910))", Wgs84),
            "synthetic-parcel",
            1d,
            ParcelBoundarySourceKind.LocalParcelFile,
            "Synthetic parcel source",
            "Synthetic license disclaimer."),
        distanceMeters);

    private static string[] ItemNames(ItemsControl control) =>
        (UIElementAutomationPeer.CreatePeerForElement(control)!.GetChildren() ?? [])
            .OfType<ListBoxItemAutomationPeer>()
            .Select(peer => peer.GetName())
            .ToArray();

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T matching) yield return matching;
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            foreach (T nested in Descendants<T>(VisualTreeHelper.GetChild(root, index))) yield return nested;
        }
    }
}
