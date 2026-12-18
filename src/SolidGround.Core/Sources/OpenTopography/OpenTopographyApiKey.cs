using System.Diagnostics;

namespace SolidGround.Core.Sources.OpenTopography;

/// <summary>
/// Wraps an OpenTopography API key so the raw value cannot be printed, logged, or otherwise surfaced
/// through a public member. The OpenTopography API accepts its key only as the "API_Key" query
/// parameter; there is no header transport, so the raw value must reach the outgoing request URI, but
/// it must never reach a log line, an exception message, or any other public accessor.
/// </summary>
[DebuggerDisplay("[REDACTED]")]
public sealed class OpenTopographyApiKey
{
    public OpenTopographyApiKey(string value)
        : this(value, OpenTopographyApiKeyOrigin.EnvironmentVariable)
    {
    }

    /// <param name="value">The raw key.</param>
    /// <param name="origin">Where the key came from, so a rejection message names the right thing to check.</param>
    public OpenTopographyApiKey(string value, OpenTopographyApiKeyOrigin origin)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException("An OpenTopography API key cannot be null or blank.", nameof(value));
        }

        if (!Enum.IsDefined(origin))
        {
            throw new ArgumentOutOfRangeException(nameof(origin));
        }

        RawValue = value;
        Origin = origin;
    }

    /// <summary>Where this key came from. Never the key itself.</summary>
    public OpenTopographyApiKeyOrigin Origin { get; }

    /// <summary>
    /// The raw key value. Restricted to SolidGround.Core so only the request builder that must transmit
    /// the key in the query string can read it. No public member of this type exposes it.
    /// </summary>
    internal string RawValue { get; }

    /// <summary>Always returns a fixed redacted placeholder; the raw key is never returned by a public member.</summary>
    public override string ToString() => "[REDACTED]";
}

/// <summary>Where an <see cref="OpenTopographyApiKey"/> came from.</summary>
public enum OpenTopographyApiKeyOrigin
{
    /// <summary>The <c>OPENTOPOGRAPHY_API_KEY</c> environment variable, or the CLI's user secret of the same name.</summary>
    EnvironmentVariable,

    /// <summary>A key the operator entered for the current host session only.</summary>
    SessionOverride,
}
