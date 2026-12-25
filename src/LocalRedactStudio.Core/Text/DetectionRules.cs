using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace LocalRedactStudio.Core.Text;

/// <summary>A built-in kind of text to look for.</summary>
/// <param name="IsSecret">Secrets are also searched for elsewhere in the text once found.</param>
public sealed record DetectionRule(string Id, string Name, string Description, string Label, bool IsSecret)
{
    /// <summary>Returns ranges in the scanned text.</summary>
    internal Func<string, IEnumerable<TextRange>> Find { get; init; } = _ => [];
}

/// <summary>
/// The built-in rules. All regular expressions run on .NET's non-backtracking engine, whose running time
/// grows linearly with the input, so a hostile log cannot stall the application.
/// </summary>
public static partial class DetectionRules
{
    internal const RegexOptions Options = RegexOptions.NonBacktracking | RegexOptions.CultureInvariant;

    internal static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    /// <summary>Words in the name of a setting that make its value a likely secret.</summary>
    private const string SecretNames =
        "password|passwd|passphrase|passcode|pwd|secret|token|api[_.-]?key|access[_.-]?key|private[_.-]?key|signing[_.-]?key"
        + "|encryption[_.-]?key|account[_.-]?key|auth[_.-]?key|credential|session[_.-]?id|sessid|bearer";

    private static readonly Regex Email = Create(
        @"[\p{L}\p{N}._%+-]+(?:'[\p{L}\p{N}._%+-]+)*(?:@|%40|\\u0040)(?:[\p{L}\p{N}](?:[\p{L}\p{M}\p{N}-]*[\p{L}\p{M}\p{N}])?\.)+(?:xn--[a-z0-9-]+|\p{L}[\p{L}\p{M}]+)");

    private static readonly Regex Ipv4 = Create(@"[0-9]{1,3}(?:\.[0-9]{1,3}){3}|ip(?:-[0-9]{1,3}){4}");

    private static readonly Regex Ipv6 = Create(@"[0-9A-Fa-f]{0,4}(?::[0-9A-Fa-f]{0,4}){2,8}(?:(?:\.[0-9]{1,3}){3})?");

    private static readonly Regex KnownToken = Create(
        @"\b(?:(?:AKIA|ASIA)[0-9A-Z]{16}"
        + @"|gh[pousr]_[A-Za-z0-9]{30,}|github_pat_[A-Za-z0-9_]{22,}"
        + @"|gl(?:pat|ptt|dt|rt|cbt)-[A-Za-z0-9_-]{20,}"
        + @"|xox[abeoprs]-[A-Za-z0-9-]{10,}|xapp-[A-Za-z0-9-]{10,}"
        + @"|AIza[0-9A-Za-z_-]{35}|ya29\.[0-9A-Za-z_-]{20,}"
        + @"|[prs]k_(?:live|test)_[0-9A-Za-z]{16,}|whsec_[0-9A-Za-z]{16,}"
        + @"|npm_[A-Za-z0-9]{30,}|pypi-[A-Za-z0-9_-]{30,}|dckr_pat_[A-Za-z0-9_-]{20,}"
        + @"|SG\.[A-Za-z0-9_-]{16,}\.[A-Za-z0-9_-]{16,}"
        + @"|hf_[A-Za-z0-9]{30,}|sk-[A-Za-z0-9_-]{20,})");

    private static readonly Regex SlackWebhook = Create(@"hooks\.slack\.com/(?:services|workflows)/(?<value>[A-Za-z0-9/_-]{10,})");

    private static readonly Regex Jwt = Create(@"\beyJ[A-Za-z0-9_-]{5,}\.[A-Za-z0-9_-]{5,}(?:\.[A-Za-z0-9_-]*)*");

    private static readonly Regex AuthorizationHeader = Create(
        @"(?i)authorization\\*[""']?\s*[:=]\s*\\*[""']?(?<value>(?:bearer|basic|token|apikey|negotiate|ntlm)\s+[^\s""'\\]+|(?:digest|aws4-hmac-sha256|oauth|signature|hawk)\s[^\r\n]+|[^\s""'\\]+)");

    private static readonly Regex BareBearer = Create(@"(?i)\bbearer\s+(?<value>[a-z0-9._~+/=-]{16,})");

    private static readonly Regex Cookie = Create(@"(?i)\bcookie\\*[""']?\s*:\s*\\*[""']?(?<value>[^\s""'\\][^\r\n""'\\]*)");

    private static readonly Regex UrlCredentials = Create(@"(?i)\b[a-z][a-z0-9+.-]*://(?<value>[^\s/""'<>]+)@");

    private static readonly Regex NamedSecret = Create(
        @"(?i)(?<name>[a-z0-9_.-]*(?:" + SecretNames + @")[a-z0-9_.-]*)\\*[""'`]?\s*(?:=>|:=|[:=])\s*"
        + @"(?:\\+""(?<value>[^""\r\n]*?)\\+""|""(?<value>(?:[^""\\\r\n]|\\[^\r\n])*)""|'(?<value>[^'\r\n]*)'|`(?<value>[^`\r\n]*)`|[""'`](?<value>[^\r\n]+)|(?<value>[^\s&;""'`][^\s&;]*))");

    private static readonly Regex CommandLineSecret = Create(
        @"(?i)(?:^|\s)--?(?<name>[a-z0-9_-]*(?:" + SecretNames + @")[a-z0-9_-]*)\s+(?:""(?<value>[^""\r\n]+)""|'(?<value>[^'\r\n]+)'|(?<value>[^\s""'-][^\s]*))");

    private static readonly Regex XmlSecret = Create(
        @"(?i)<(?<name>[a-z0-9_.:-]*(?:" + SecretNames + @")[a-z0-9_.-]*)(?:\s[^<>]*)?>(?<value>[^<]+)</");

    private static readonly Regex NextSetting = Create(@"^,\s*[""']?[\w.-]+[""']?\s*[:=]");

    /// <summary>Order matters only for the label of equally long overlapping findings: the first rule wins.</summary>
    public static IReadOnlyList<DetectionRule> All { get; } =
    [
        new("private-key", "Private keys", "PEM and PGP private key blocks, also when the end is cut off.", "PRIVATE-KEY", true)
        {
            Find = FindPrivateKeys,
        },
        new("known-token", "Access tokens", "Tokens with a known prefix: AWS, GitHub, GitLab, Slack, Google, Stripe, npm, PyPI, Docker, SendGrid, Hugging Face, sk-…", "TOKEN", true)
        {
            Find = text => Matches(KnownToken, text).Concat(Values(SlackWebhook, text)),
        },
        new("jwt", "JSON Web Tokens", "Three Base64 parts that start with eyJ.", "JWT", true)
        {
            Find = text => Matches(Jwt, text),
        },
        new("http-auth", "HTTP credentials", "Authorization and Cookie headers and Bearer tokens.", "AUTH", true)
        {
            Find = text => Values(AuthorizationHeader, text).Concat(Values(BareBearer, text)).Concat(Values(Cookie, text)),
        },
        new("url-credentials", "Credentials in URLs", "The user name and password part of scheme://user:password@host.", "URL-CREDENTIALS", true)
        {
            // "ssh://git@host" is a fixed account name, not a credential.
            Find = text => Values(UrlCredentials, text)
                .Where(r => r.Length >= 16 || text.AsSpan(r.Start, r.Length).Contains(':')),
        },
        new("named-secret", "Named secrets", "Values of settings called password, secret, token, api_key and similar, in key=value, JSON, YAML, XML and command lines.", "SECRET", true)
        {
            Find = FindNamedSecrets,
        },
        new("email", "Email addresses", "Including international and URL-encoded ones.", "EMAIL", false)
        {
            Find = text => Matches(Email, text),
        },
        new("ipv4", "IPv4 addresses", "Four numbers from 0 to 255. Version numbers with four parts look the same.", "IP", false)
        {
            Find = FindIpv4,
        },
        new("ipv6", "IPv6 addresses", "Full, shortened and IPv4-mapped forms.", "IP", false)
        {
            Find = FindIpv6,
        },
    ];

    internal static Regex Create(string pattern, RegexOptions extra = RegexOptions.None) => new(pattern, Options | extra, Timeout);

    internal static IEnumerable<TextRange> Matches(Regex regex, string text)
    {
        for (var match = regex.Match(text); match.Success; match = match.NextMatch())
        {
            if (match.Length > 0)
            {
                yield return new TextRange(match.Index, match.Length);
            }
        }
    }

    private static IEnumerable<TextRange> Values(Regex regex, string text)
    {
        for (var match = regex.Match(text); match.Success; match = match.NextMatch())
        {
            var value = match.Groups["value"];
            if (value.Length > 0)
            {
                yield return new TextRange(value.Index, value.Length);
            }
        }
    }

    private static IEnumerable<TextRange> FindIpv4(string text)
    {
        foreach (var range in Matches(Ipv4, text))
        {
            var before = range.Start > 0 ? text[range.Start - 1] : ' ';
            var after = range.End < text.Length ? text[range.End] : ' ';
            var afterThat = range.End + 1 < text.Length ? text[range.End + 1] : ' ';
            if (char.IsAsciiDigit(before) || before == '.' || char.IsAsciiDigit(after) || (after == '.' && char.IsAsciiDigit(afterThat)))
            {
                continue;
            }

            var isHostName = text[range.Start] == 'i';
            var digits = text.Substring(range.Start + (isHostName ? 3 : 0), range.Length - (isHostName ? 3 : 0));
            if (digits.Split(isHostName ? '-' : '.').All(p => int.Parse(p, CultureInfo.InvariantCulture) <= 255))
            {
                yield return range;
            }
        }
    }

    private static IEnumerable<TextRange> FindIpv6(string text)
    {
        foreach (var match in Matches(Ipv6, text))
        {
            // "from:2001:db8::1:" has separators that are not part of the address.
            var (start, end) = (match.Start, match.End);
            if (text[start] == ':' && text[start + 1] != ':')
            {
                start++;
            }

            if (text[end - 1] == ':' && text[end - 2] != ':')
            {
                end--;
            }

            var before = start > 0 ? text[start - 1] : ' ';
            var after = end < text.Length ? text[end] : ' ';
            if (char.IsLetterOrDigit(before) || before == '_' || char.IsLetterOrDigit(after) || after == '_')
            {
                continue;
            }

            // Without a digit it is far more likely to be code, such as "a::b".
            var candidate = text.AsSpan(start, end - start);
            if (candidate.ContainsAnyInRange('0', '9')
                && IPAddress.TryParse(candidate, out var address)
                && address.AddressFamily == AddressFamily.InterNetworkV6)
            {
                yield return new TextRange(start, end - start);
            }
        }
    }

    private static IEnumerable<TextRange> FindNamedSecrets(string text)
    {
        foreach (var regex in (Regex[])[NamedSecret, CommandLineSecret, XmlSecret])
        {
            for (var match = regex.Match(text); match.Success; match = match.NextMatch())
            {
                var value = match.Groups["value"];
                var quoted = value.Index > 0 && value.Length > 0 && text[value.Index - 1] is '"' or '\'' or '`' or '>';
                var length = quoted ? value.Length : BareLength(value.Value);
                if (length > 0 && !IsHarmless(match.Groups["name"].Value, text.AsSpan(value.Index, length)))
                {
                    yield return new TextRange(value.Index, length);
                }
            }
        }
    }

    /// <summary>An unquoted value ends before ", next=" and before closing punctuation.</summary>
    private static int BareLength(string value)
    {
        for (var comma = value.IndexOf(','); comma >= 0; comma = value.IndexOf(',', comma + 1))
        {
            if (comma == value.Length - 1 || NextSetting.IsMatch(value[comma..Math.Min(value.Length, comma + 200)]))
            {
                value = value[..comma];
                break;
            }
        }

        return value.AsSpan().TrimEnd("\"'`,)]}>").Length;
    }

    private static bool IsHarmless(string name, ReadOnlySpan<char> value)
    {
        if (!value.ContainsAnyExcept("*•xX.…") || value.StartsWith("[REDACTED") || value.StartsWith("<redacted"))
        {
            return true;
        }

        foreach (var word in (ReadOnlySpan<string>)["null", "none", "nil", "undefined", "true", "false"])
        {
            if (value.Equals(word, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        // "max_tokens=4096" counts tokens.
        return name.EndsWith("tokens", StringComparison.OrdinalIgnoreCase) && !value.ContainsAnyExceptInRange('0', '9');
    }

    private static IEnumerable<TextRange> FindPrivateKeys(string text)
    {
        const string Begin = "-----BEGIN ";
        var position = 0;
        while ((position = text.IndexOf(Begin, position, StringComparison.Ordinal)) >= 0)
        {
            var headerEnd = text.IndexOf("-----", position + Begin.Length, Math.Min(80, text.Length - position - Begin.Length), StringComparison.Ordinal);
            if (headerEnd < 0 || !text.AsSpan(position, headerEnd - position).Contains("PRIVATE KEY", StringComparison.Ordinal))
            {
                position += Begin.Length;
                continue;
            }

            var end = EndOfKey(text, headerEnd + 5);
            yield return new TextRange(position, end - position);
            position = end;
        }
    }

    /// <summary>
    /// The end marker, unless another block starts first or it is missing. Then the key runs as long as the
    /// lines still look like Base64.
    /// </summary>
    private static int EndOfKey(string text, int start)
    {
        var limit = text.IndexOf("-----BEGIN ", start, StringComparison.Ordinal);
        limit = limit < 0 ? text.Length : limit;
        var marker = text.IndexOf("-----END ", start, limit - start, StringComparison.Ordinal);
        if (marker >= 0)
        {
            var close = text.IndexOf("-----", marker + 9, Math.Min(80, text.Length - marker - 9), StringComparison.Ordinal);
            return close >= 0 ? close + 5 : marker + 8;
        }

        var end = start;
        while (end < limit)
        {
            var lineEnd = text.IndexOf('\n', end, limit - end);
            lineEnd = lineEnd < 0 ? limit : lineEnd + 1;
            var line = text.AsSpan(end, lineEnd - end).Trim();
            if (line.ContainsAny(' ', '\t') && !line.Contains(": ", StringComparison.Ordinal))
            {
                break;
            }

            end = lineEnd;
        }

        return end;
    }
}
