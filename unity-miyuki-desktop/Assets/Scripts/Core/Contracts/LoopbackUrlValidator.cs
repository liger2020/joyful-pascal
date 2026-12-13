using System;
using System.Globalization;

namespace JoyfulPascal.Desktop.AI
{
    /// <summary>
    /// Strict loopback-only URL allowlist validator guarding all local HTTP requests against SSRF.
    /// Rejects non-HTTP schemes, embedded userinfo, fragments, non-standard ports, and alternative
    /// IP representations (decimal, octal, hex, short IPv4) before System.Uri canonicalization.
    /// </summary>
    public static class LoopbackUrlValidator
    {
        public const int MinPort = 1;
        public const int MaxPort = 65535;
        private const string HttpPrefix = "http://";

        /// <summary>
        /// Checks whether a host token literally matches an allowed loopback host.
        /// </summary>
        public static bool IsAllowedLoopbackHost(string host)
        {
            if (string.IsNullOrEmpty(host)) return false;

            return string.Equals(host, "127.0.0.1", StringComparison.Ordinal) ||
                   string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(host, "[::1]", StringComparison.Ordinal) ||
                   string.Equals(host, "::1", StringComparison.Ordinal);
        }

        /// <summary>
        /// Returns true if <paramref name="rawUrl"/> is a strictly valid loopback http:// URL.
        /// </summary>
        public static bool IsValidLoopbackUrl(string rawUrl)
        {
            return TryValidate(rawUrl, out _, out _);
        }

        /// <summary>
        /// Strictly validates <paramref name="rawUrl"/> against the loopback allowlist.
        /// </summary>
        public static bool TryValidate(string rawUrl, out Uri normalizedUri, out string error)
        {
            normalizedUri = null;

            if (string.IsNullOrWhiteSpace(rawUrl))
            {
                error = "URL cannot be empty.";
                return false;
            }

            string trimmed = rawUrl.Trim();
            for (int i = 0; i < trimmed.Length; i++)
            {
                char ch = trimmed[i];
                if (char.IsControl(ch) || char.IsWhiteSpace(ch))
                {
                    error = "URL contains disallowed whitespace or control characters.";
                    return false;
                }
            }

            if (trimmed.IndexOf('#') >= 0)
            {
                error = "URL fragments (#) are not permitted.";
                return false;
            }

            if (!trimmed.StartsWith(HttpPrefix, StringComparison.OrdinalIgnoreCase))
            {
                error = "Only http:// loopback URLs are permitted.";
                return false;
            }

            if (!TryExtractAndValidateAuthority(trimmed, out string rawHost, out int? explicitPort, out error))
            {
                return false;
            }

            if (!Uri.TryCreate(trimmed, UriKind.Absolute, out Uri candidate))
            {
                error = "URL could not be parsed as an absolute URI.";
                return false;
            }

            if (!string.Equals(candidate.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase))
            {
                error = $"Disallowed URI scheme '{candidate.Scheme}'. Only http is permitted.";
                return false;
            }

            if (!string.IsNullOrEmpty(candidate.UserInfo))
            {
                error = "Embedded userinfo credentials are not permitted.";
                return false;
            }

            if (!string.IsNullOrEmpty(candidate.Fragment))
            {
                error = "URL fragments (#) are not permitted.";
                return false;
            }

            if (candidate.Port < MinPort || candidate.Port > MaxPort)
            {
                error = $"Port {candidate.Port} is outside allowed range {MinPort}-{MaxPort}.";
                return false;
            }

            if (explicitPort.HasValue && candidate.Port != explicitPort.Value)
            {
                error = "Parsed URI port mismatch.";
                return false;
            }

            if (!candidate.IsLoopback || !IsAllowedLoopbackHost(candidate.Host) || !HostsAgree(rawHost, candidate.Host))
            {
                error = $"Host '{candidate.Host}' is not an allowed loopback address.";
                return false;
            }

            normalizedUri = candidate;
            error = string.Empty;
            return true;
        }

        /// <summary>
        /// Validates <paramref name="baseUrl"/> and safely appends <paramref name="relativePath"/>,
        /// re-validating the combined URI before returning.
        /// </summary>
        public static Uri BuildEndpointUri(string baseUrl, string relativePath)
        {
            if (!TryBuildEndpointUri(baseUrl, relativePath, out Uri endpointUri, out string error))
            {
                throw new ArgumentException(error, nameof(baseUrl));
            }

            return endpointUri;
        }

        /// <summary>
        /// Validates <paramref name="baseUrl"/> and attempts to append <paramref name="relativePath"/>.
        /// </summary>
        public static bool TryBuildEndpointUri(string baseUrl, string relativePath, out Uri endpointUri, out string error)
        {
            endpointUri = null;
            if (!TryValidate(baseUrl, out Uri validatedBase, out error))
            {
                return false;
            }

            string rel = relativePath == null ? string.Empty : relativePath.Trim();
            if (rel.Length == 0)
            {
                endpointUri = validatedBase;
                error = string.Empty;
                return true;
            }

            if (rel.Contains("://") ||
                rel.StartsWith("//", StringComparison.Ordinal) ||
                rel.IndexOf('#') >= 0 ||
                rel.IndexOf('@') >= 0 ||
                rel.IndexOf('\\') >= 0)
            {
                error = "Relative endpoint path contains disallowed URI characters.";
                return false;
            }

            if (!rel.StartsWith("/", StringComparison.Ordinal))
            {
                rel = "/" + rel;
            }

            string basePath = validatedBase.GetLeftPart(UriPartial.Path).TrimEnd('/');
            string combined = basePath + rel;
            return TryValidate(combined, out endpointUri, out error);
        }

        private static bool TryExtractAndValidateAuthority(
            string url,
            out string rawHost,
            out int? explicitPort,
            out string error)
        {
            rawHost = string.Empty;
            explicitPort = null;

            int start = HttpPrefix.Length;
            int slashIdx = url.IndexOf('/', start);
            int queryIdx = url.IndexOf('?', start);
            int end = url.Length;
            if (slashIdx >= 0 && slashIdx < end) end = slashIdx;
            if (queryIdx >= 0 && queryIdx < end) end = queryIdx;

            if (end <= start)
            {
                error = "URL authority is missing.";
                return false;
            }

            string authority = url.Substring(start, end - start);
            if (authority.IndexOf('\\') >= 0)
            {
                error = "Backslashes are not permitted in URL authority.";
                return false;
            }

            if (authority.IndexOf('@') >= 0)
            {
                error = "Embedded userinfo (@) is not permitted in URLs.";
                return false;
            }

            string portToken = null;
            if (authority[0] == '[')
            {
                int closeBracket = authority.IndexOf(']');
                if (closeBracket < 0)
                {
                    error = "Unclosed IPv6 host bracket.";
                    return false;
                }

                rawHost = authority.Substring(0, closeBracket + 1);
                if (!string.Equals(rawHost, "[::1]", StringComparison.Ordinal))
                {
                    error = $"Disallowed IPv6 host '{rawHost}'. Only [::1] is permitted.";
                    return false;
                }

                if (closeBracket + 1 < authority.Length)
                {
                    if (authority[closeBracket + 1] != ':')
                    {
                        error = "Unexpected trailing characters after IPv6 host.";
                        return false;
                    }

                    portToken = authority.Substring(closeBracket + 2);
                }
            }
            else
            {
                if (authority.IndexOf(']') >= 0)
                {
                    error = "Unexpected closing bracket in URL host.";
                    return false;
                }

                int colonIdx = authority.IndexOf(':');
                if (colonIdx >= 0)
                {
                    if (authority.IndexOf(':', colonIdx + 1) >= 0)
                    {
                        error = "Multiple colons in unbracketed host are not permitted.";
                        return false;
                    }

                    rawHost = authority.Substring(0, colonIdx);
                    portToken = authority.Substring(colonIdx + 1);
                }
                else
                {
                    rawHost = authority;
                }

                if (!string.Equals(rawHost, "127.0.0.1", StringComparison.Ordinal) &&
                    !string.Equals(rawHost, "localhost", StringComparison.OrdinalIgnoreCase))
                {
                    error = $"Host '{rawHost}' is not in the literal loopback allowlist (127.0.0.1, localhost, [::1]).";
                    return false;
                }
            }

            if (portToken != null)
            {
                if (!TryParsePortToken(portToken, out int port, out error))
                {
                    return false;
                }

                explicitPort = port;
            }

            error = string.Empty;
            return true;
        }

        private static bool TryParsePortToken(string portToken, out int port, out string error)
        {
            port = 0;
            if (string.IsNullOrEmpty(portToken) || portToken.Length > 5 || portToken[0] == '0')
            {
                error = $"Invalid port specification '{portToken}'.";
                return false;
            }

            for (int i = 0; i < portToken.Length; i++)
            {
                char ch = portToken[i];
                if (ch < '0' || ch > '9')
                {
                    error = $"Port '{portToken}' must be numeric.";
                    return false;
                }
            }

            if (!int.TryParse(portToken, NumberStyles.None, CultureInfo.InvariantCulture, out port) ||
                port < MinPort || port > MaxPort)
            {
                error = $"Port '{portToken}' must be between {MinPort} and {MaxPort}.";
                return false;
            }

            error = string.Empty;
            return true;
        }

        private static bool HostsAgree(string rawHost, string uriHost)
        {
            if (string.Equals(rawHost, "[::1]", StringComparison.Ordinal))
            {
                return string.Equals(uriHost, "[::1]", StringComparison.Ordinal) ||
                       string.Equals(uriHost, "::1", StringComparison.Ordinal);
            }

            return string.Equals(rawHost, uriHost, StringComparison.OrdinalIgnoreCase);
        }
    }
}
