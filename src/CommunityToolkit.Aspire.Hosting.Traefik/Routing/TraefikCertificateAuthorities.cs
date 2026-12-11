// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace CommunityToolkit.Aspire.Hosting.Traefik;

/// <summary>
/// Checks the items of <see cref="TraefikBackendTlsOptions.RootCertificateAuthorities"/>, which Traefik reads as PEM
/// content or as a file path in its container. Traefik only reports a problem with one when the route is used.
/// </summary>
internal static class TraefikCertificateAuthorities
{
    // RFC 7468 labels a certificate `CERTIFICATE`. .NET has no public constant for it.
    private const string CertificateLabel = "CERTIFICATE";

    private const string PemBoundary = "-----BEGIN";

    /// <summary>
    /// Validates a certificate authority: PEM content that is one or more valid certificates, or an absolute path in a
    /// Linux container.
    /// </summary>
    /// <param name="value">The item, as the AppHost set it.</param>
    /// <returns>
    /// <see cref="ValidationResult.Success"/> when the item is valid; otherwise a result whose
    /// <see cref="ValidationResult.ErrorMessage"/> says what is wrong, phrased to follow a description of the item, such
    /// as "A certificate authority of the route 'api'".
    /// </returns>
    public static ValidationResult? Validate(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return Invalid("is empty.");
        }

        if (value.Contains(PemBoundary, StringComparison.Ordinal))
        {
            return GetPemProblem(value) is { } problem ? Invalid($"isn't valid PEM: {problem}") : ValidationResult.Success;
        }

        return IsContainerAbsolutePath(value)
            ? ValidationResult.Success
            : Invalid($"'{value}' is neither a PEM certificate nor an absolute path inside the Traefik container, such as '/certs/ca.pem'.");

        static ValidationResult Invalid(string message) =>
            new(message, [nameof(TraefikBackendTlsOptions.RootCertificateAuthorities)]);
    }

    /// <summary>
    /// Checks PEM content: one or more blocks, each a certificate, as a CA bundle file holds them.
    /// </summary>
    /// <param name="pem">The PEM content.</param>
    /// <returns>What is wrong with it, or <see langword="null"/> when it is valid.</returns>
    private static string? GetPemProblem(string pem)
    {
        var remaining = pem.AsSpan();
        var count = 0;

        while (PemEncoding.TryFind(remaining, out var fields))
        {
            // TryFind skips a block whose base64 is malformed or whose END line is missing or doesn't match, and finds
            // the next valid one, so the skipped text before it is checked too.
            if (remaining[..fields.Location.Start].Contains(PemBoundary, StringComparison.Ordinal))
            {
                return Malformed(count);
            }

            var label = remaining[fields.Label];
            if (!label.SequenceEqual(CertificateLabel))
            {
                return $"it contains a '{label}' block, but only certificates ('{CertificateLabel}') can be trusted.";
            }

            // TryFind has checked the base64, so it decodes to exactly DecodedDataLength bytes.
            var der = new byte[fields.DecodedDataLength];
            Convert.TryFromBase64Chars(remaining[fields.Base64Data], der, out _);

            // X509CertificateLoader has no Try method, so this is the only way to check the content is a certificate.
            try
            {
                using var certificate = X509CertificateLoader.LoadCertificate(der);
            }
            catch (CryptographicException exception)
            {
                return $"certificate {count + 1} can't be read ({exception.Message}).";
            }

            count++;
            remaining = remaining[fields.Location.End..];
        }

        if (remaining.Contains(PemBoundary, StringComparison.Ordinal))
        {
            return Malformed(count);
        }

        return count == 0 ? "it contains no certificate." : null;

        static string Malformed(int count) => count == 0
            ? "its first block has no matching END line, or its base64 data is malformed."
            : $"the block after certificate {count} has no matching END line, or its base64 data is malformed.";
    }

    /// <summary>
    /// Gets a value indicating whether <paramref name="path"/> is an absolute path in a Linux container, such as
    /// <c>/certs/ca.pem</c>.
    /// </summary>
    /// <remarks>
    /// The path is read by Traefik in its Linux container, so it follows Linux rules wherever the AppHost runs:
    /// <c>Path.IsPathRooted</c> and <c>Path.DirectorySeparatorChar</c> would follow the AppHost's operating system and
    /// accept <c>C:\certs\ca.pem</c> on Windows.
    /// </remarks>
    private static bool IsContainerAbsolutePath(string path) =>
        path.StartsWith('/') && !path.Contains('\n') && !path.Contains('\r');
}
