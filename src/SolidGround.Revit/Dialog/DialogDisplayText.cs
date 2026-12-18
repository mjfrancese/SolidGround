using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using SolidGround.Core.Processing;
using SolidGround.Core.Simplification;
using SolidGround.Core.Sources;
using SolidGround.Core.Sources.CountyParcels;
using SolidGround.Core.Units;

namespace SolidGround.Revit.Dialog;

/// <summary>
/// The one place that turns a choice or list item into the plain-English text an operator sees and a screen
/// reader announces. Internal enum member names and record dumps never reach the UI through this class.
/// </summary>
internal static class DialogDisplayText
{
    internal const string NotSet = "Not set";

    internal static string Describe(object? value) => value switch
    {
        null => NotSet,
        string text => text,
        LocationEntryMode mode => Describe(mode),
        TerrainAcquisitionMode mode => Describe(mode),
        LengthUnit unit => Describe(unit),
        DistanceDisplayFormat format => format switch
        {
            DistanceDisplayFormat.UsSurveyFeet => "U.S. survey feet",
            DistanceDisplayFormat.InternationalFeet => "International feet",
            DistanceDisplayFormat.InternationalInches => "International inches",
            DistanceDisplayFormat.FeetAndInches => "Feet and inches",
            DistanceDisplayFormat.Metres => "Meters",
            _ => format.ToString(),
        },
        SimplificationMethod method => method switch
        {
            SimplificationMethod.CurvatureAware => "Curvature-aware (recommended)",
            SimplificationMethod.TinError => "TIN error",
            SimplificationMethod.UniformSampler => "Simple sampling",
            _ => method.ToString(),
        },
        AddressGeocoderProvider provider => provider switch
        {
            AddressGeocoderProvider.Census => "Census (keyless default)",
            AddressGeocoderProvider.Geocodio => "Geocodio",
            AddressGeocoderProvider.Esri => "Esri",
            _ => provider.ToString(),
        },
        LocalOriginKind kind => kind switch
        {
            LocalOriginKind.AreaCentroid => "Centered on parcel or terrain (recommended)",
            LocalOriginKind.Centroid => "Centered on terrain grid envelope",
            LocalOriginKind.Southwest => "Southwest of terrain grid",
            LocalOriginKind.Explicit => "Explicit raw X/Y/Z",
            _ => kind.ToString(),
        },
        AddressGeocodeCandidate location => location.MatchedAddress,
        ParcelProximityCandidate parcel => parcel.DistanceMeters == 0d
            ? $"Parcel {parcel.Candidate.ParcelId}, contains the location"
            : $"Parcel {parcel.Candidate.ParcelId}, nearby",
        NamedElevationCandidate level => level.Name,
        NamedCandidate named => named.Name,
        CountyParcelServiceLayerMetadata layer => layer.DisplayName,
        _ => value.ToString() ?? string.Empty,
    };

    internal static string Describe(LocationEntryMode mode) => mode switch
    {
        LocationEntryMode.Address => "Street address",
        LocationEntryMode.Coordinates => "Latitude and longitude",
        LocationEntryMode.BoundingBox => "Bounding box",
        LocationEntryMode.Radius => "Point and radius",
        LocationEntryMode.LocalGeometry => "Local polygon (GeoJSON or WKT)",
        _ => mode.ToString(),
    };

    internal static string Describe(TerrainAcquisitionMode mode) => mode switch
    {
        TerrainAcquisitionMode.Fetch => "Live USGS 1 m",
        TerrainAcquisitionMode.Process => "Local raster (.asc)",
        _ => mode.ToString(),
    };

    internal static string Describe(LengthUnit unit) => unit switch
    {
        LengthUnit.UsSurveyFoot => "U.S. survey foot",
        LengthUnit.InternationalFoot => "International foot",
        LengthUnit.Meter => "Meters",
        _ => unit.ToString(),
    };

    /// <summary>An item template that shows <see cref="Describe(object?)"/> for each choice.</summary>
    internal static DataTemplate ItemTemplate()
    {
        FrameworkElementFactory text = new(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty, new Binding { Converter = Converter.Instance });
        return new DataTemplate { VisualTree = text };
    }

    /// <summary>Binds a value through <see cref="Describe(object?)"/>; used for templates and item automation names.</summary>
    internal sealed class Converter : IValueConverter
    {
        internal static readonly Converter Instance = new();

        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => Describe(value);

        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
    }
}
