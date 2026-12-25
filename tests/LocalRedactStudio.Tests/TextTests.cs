using System.Diagnostics;
using System.Text;
using LocalRedactStudio.Core;
using LocalRedactStudio.Core.Text;

namespace LocalRedactStudio.Tests;

/// <summary>
/// Token-like values are put together at run time, so that secret scanners do not report this file. All of
/// them are made up; addresses come from the ranges reserved for documentation.
/// </summary>
public class TextTests
{
    private const string Filler = "0123456789abcdefghijABCDEFGHIJ0123456789";

    private static string Redact(string text, DetectionSettings? settings = null) =>
        TextRedactor.Apply(text, Detect(text, settings ?? new DetectionSettings { FindRepeats = false }).Findings).Text;

    private static DetectionResult Detect(string text, DetectionSettings settings) =>
        TextDetector.Detect(text, settings, TestContext.Current.CancellationToken);

    [Theory]
    [InlineData("mail from <ada@example.com>, ok", "mail from <[REDACTED:EMAIL]>, ok")]
    [InlineData("ada.l+tag@mail.example.co.uk.", "[REDACTED:EMAIL].")]
    [InlineData("?user=ada%40example.com&x=1", "?user=[REDACTED:EMAIL]&x=1")]
    [InlineData("äiti@esimerkki.example ja 用户@例子.测试", "[REDACTED:EMAIL] ja [REDACTED:EMAIL]")]
    [InlineData("a@xn--bcher-kva.example", "[REDACTED:EMAIL]")]
    [InlineData("ada＠example．com", "[REDACTED:EMAIL]")]
    [InlineData("GET /users/ada@example.com/x by 'o'brien@example.com'", "GET /users/[REDACTED:EMAIL]/x by '[REDACTED:EMAIL]'")]
    [InlineData("a@b, @handle, x@localhost", "a@b, @handle, x@localhost")]
    public void Emails(string text, string expected) => Assert.Equal(expected, Redact(text));

    [Fact]
    public void LongLocalPartsAreCoveredCompletely() =>
        Assert.Equal("<[REDACTED:EMAIL]>", Redact($"<bounce+{new string('a', 500)}@example.com>"));

    [Theory]
    [InlineData("from 192.0.2.17:443", "from [REDACTED:IP]:443")]
    [InlineData("192.0.2.1,192.0.2.2 192.0.2.3.", "[REDACTED:IP],[REDACTED:IP] [REDACTED:IP].")]
    [InlineData("192.0.2.0/24", "[REDACTED:IP]/24")]
    [InlineData("host ip-192-0-2-1.internal", "host [REDACTED:IP].internal")]
    [InlineData("build 10.0.26100.1 and 1.2.3 and 1.2.3.4.5", "build 10.0.26100.1 and 1.2.3 and 1.2.3.4.5")]
    [InlineData("at 2001:db8::1: refused", "at [REDACTED:IP]: refused")]
    [InlineData("from:2001:db8:0:0:0:0:0:1", "from:[REDACTED:IP]")]
    [InlineData("[2001:DB8::8a2e:370:7334]:8080", "[[REDACTED:IP]]:8080")]
    [InlineData("::ffff:192.0.2.1 fe80::1%eth0", "[REDACTED:IP] [REDACTED:IP]%eth0")]
    [InlineData("12:34:56 00:1a:2b:3c:4d:5e std::vector a::b", "12:34:56 00:1a:2b:3c:4d:5e std::vector a::b")]
    public void IpAddresses(string text, string expected) => Assert.Equal(expected, Redact(text));

    [Theory]
    [InlineData("password=hunter2 user=ada", "password=[REDACTED:SECRET] user=ada")]
    [InlineData("DB_PASSWORD: 'two words'", "DB_PASSWORD: '[REDACTED:SECRET]'")]
    [InlineData("""{"apiKey":"a\"b c","n":1}""", """{"apiKey":"[REDACTED:SECRET]","n":1}""")]
    [InlineData("""{\"client_secret\":\"abc def\",\"n\":1}""", """{\"client_secret\":\"[REDACTED:SECRET]\",\"n\":1}""")]
    [InlineData("secret=abc,def, next=1", "secret=[REDACTED:SECRET], next=1")]
    [InlineData("(token=abc,user=ada)", "(token=[REDACTED:SECRET],user=ada)")]
    [InlineData("?access_token=abc.def&page=2", "?access_token=[REDACTED:SECRET]&page=2")]
    [InlineData("password=\"never closed and long", "password=\"[REDACTED:SECRET]")]
    [InlineData("tool --db-password hunter2 --verbose", "tool --db-password [REDACTED:SECRET] --verbose")]
    [InlineData("<Password>hunter2</Password>", "<Password>[REDACTED:SECRET]</Password>")]
    [InlineData("salasana password => pässi🔑wörd", "salasana password => [REDACTED:SECRET]")]
    [InlineData("password=null token=\"\" secret=**** max_tokens=4096", "password=null token=\"\" secret=**** max_tokens=4096")]
    public void NamedSecrets(string text, string expected) => Assert.Equal(expected, Redact(text));

    [Theory]
    [InlineData("Authorization: Bearer abc.def-123 200", "Authorization: [REDACTED:AUTH] 200")]
    [InlineData("curl -H 'Authorization: Basic YWRhOnB3' https://example.com", "curl -H 'Authorization: [REDACTED:AUTH]' https://example.com")]
    [InlineData("\"authorization\": \"abcdef\"", "\"authorization\": \"[REDACTED:AUTH]\"")]
    [InlineData("Set-Cookie: sid=abc; Path=/", "Set-Cookie: [REDACTED:AUTH]")]
    [InlineData("postgres://app:pa:ss@db.example/x", "postgres://[REDACTED:URL-CREDENTIALS]@db.example/x")]
    [InlineData("git clone ssh://git@example.com/a", "git clone ssh://git@example.com/a")]
    public void CredentialsInHeadersAndUrls(string text, string expected) =>
        Assert.Equal(expected, Redact(text, new DetectionSettings { FindRepeats = false, DisabledRules = ["email"] }));

    [Fact]
    public void AUrlPasswordIsNotMistakenForAnEmailAddress()
    {
        Assert.Equal("redis://[REDACTED:URL-CREDENTIALS]@db.example.net:6379", Redact("redis://app:pa55@db.example.net:6379"));
        Assert.Equal("https://[REDACTED:URL-CREDENTIALS]@db.example.net", Redact("https://ada@example.com:pa55@db.example.net"));
    }

    [Fact]
    public void TokensWithKnownPrefixes()
    {
        string[] tokens =
        [
            "AKIA" + "IOSFODNN7EXAMPLE",
            "ghp" + "_" + Filler[..36],
            "github" + "_pat_" + Filler[..30],
            "glpat" + "-" + Filler[..20],
            "xoxb" + "-" + "123456789012-abcdef",
            "AIza" + Filler[..35],
            "sk" + "_live_" + Filler[..24],
            "npm" + "_" + Filler[..36],
            "sk" + "-" + Filler[..32],
        ];
        foreach (var token in tokens)
        {
            Assert.Equal("x [REDACTED:TOKEN], y", Redact($"x {token}, y"));
        }

        var jwt = "eyJ" + "hbGciOiJub25lIn0" + ".eyJ" + "zdWIiOiJhZGEifQ" + ".c2ln";
        Assert.Equal("got [REDACTED:JWT] ok", Redact($"got {jwt} ok"));
    }

    [Fact]
    public void PrivateKeys()
    {
        var begin = "-----BEGIN " + "OPENSSH PRIVATE KEY-----";
        var end = "-----END " + "OPENSSH PRIVATE KEY-----";
        Assert.Equal("a\n[REDACTED:PRIVATE-KEY]\nb", Redact($"a\n{begin}\n{Filler}\n{Filler}\n{end}\nb"));
        Assert.Equal("\"[REDACTED:PRIVATE-KEY]\\n\"", Redact($"\"{begin}\\n{Filler}\\n{end}\\n\""));
        // Cut off: everything that still looks like the key goes, the next log line stays.
        Assert.Equal("[REDACTED:PRIVATE-KEY]10:00 started again", Redact($"{begin}\n{Filler}\n{Filler}\n10:00 started again"));
        var certificate = "-----BEGIN CERTIFICATE-----\nabc\n-----END CERTIFICATE-----";
        Assert.Equal(certificate, Redact(certificate));
    }

    [Fact]
    public void InvisibleCharactersAndColourCodesDoNotHideValues()
    {
        Assert.Equal("[REDACTED:EMAIL]", Redact("ada@exa\u200Bmple\u00AD.com"));
        Assert.Equal("password=[REDACTED:SECRET] x", Redact("password=hun\u2060ter2 x"));
        Assert.Equal("\u001b[32m[REDACTED:IP]\u001b[0mnext", Redact("\u001b[32m192.0.2.1\u001b[0mnext"));
        Assert.Equal("[REDACTED:EMAIL]", Redact("ada\u001b[1m@example\u001b[0m.com"));
    }

    [Fact]
    public void RepeatsOfASecretAreProposed()
    {
        const string Text = "password=hunter22\nlogin with hunter22 failed\npassword: required\nis required";
        var found = Detect(Text, new DetectionSettings()).Findings;
        Assert.Equal(3, found.Count);
        Assert.Equal(TextFinding.RepeatRule, found[1].RuleId);
        Assert.DoesNotContain("hunter22", TextRedactor.Apply(Text, found).Text, StringComparison.Ordinal);

        var partial = TextRedactor.Apply(Text, found.Where(f => f.RuleId != TextFinding.RepeatRule));
        Assert.Equal(2, partial.RemainingValues);
        Assert.Equal(1, TextRedactor.Apply(Text, found).RemainingValues);
    }

    [Fact]
    public void EveryRuleCanBeSwitchedOff()
    {
        var all = new DetectionSettings { DisabledRules = [.. DetectionRules.All.Select(r => r.Id)] };
        const string Text = "ada@example.com 192.0.2.1 password=hunter2";
        Assert.Equal(Text, Redact(Text, all));
        Assert.Equal("ada@example.com [REDACTED:IP] password=[REDACTED:SECRET]", Redact(Text, new DetectionSettings { DisabledRules = ["email"] }));
    }

    [Fact]
    public void CustomPatterns()
    {
        var settings = new DetectionSettings { CustomPatterns = [new("Acme (Oy)", IsRegex: false), new("PRJ-[0-9]+", IsRegex: true, MatchCase: true)] };
        Assert.Equal("[REDACTED:CUSTOM]: [REDACTED:CUSTOM], prj-7", Redact("ACME (oy): PRJ-42, prj-7", settings));
        Assert.Throws<RedactionException>(() => new CustomPattern("(", IsRegex: true).Validate());
        Assert.Throws<RedactionException>(() => new CustomPattern("(?<=a)b", IsRegex: true).Validate());
        Assert.Throws<RedactionException>(() => new CustomPattern(" ", IsRegex: false).Validate());
        // Matches of nothing are ignored instead of filling the text with placeholders.
        Assert.Equal("abc", Redact("abc", new DetectionSettings { CustomPatterns = [new("z*", IsRegex: true)] }));
    }

    [Fact]
    public void SettingsSurviveARoundTripAndBadFilesAreExplained()
    {
        var settings = new DetectionSettings { DisabledRules = ["ipv4"], CustomPatterns = [new("Ä", IsRegex: false)], FindRepeats = false };
        var read = DetectionSettings.FromJson(settings.ToJson());
        Assert.Equal(settings.DisabledRules, read.DisabledRules);
        Assert.Equal(settings.CustomPatterns, read.CustomPatterns);
        Assert.False(read.FindRepeats);
        foreach (var bad in (string[])["", "null", "[]", "{\"version\":2}", "{\"unknown\":1}", "{\"customPatterns\":[null]}", "{\"customPatterns\":null}", "{\"customPatterns\":[{\"pattern\":\"(\",\"isRegex\":true}]}"])
        {
            Assert.Throws<RedactionException>(() => DetectionSettings.FromJson(bad));
        }
    }

    [Fact]
    public void OverlappingFindingsAreJoined()
    {
        TextFinding[] findings = [new(new(0, 4), "a", "A"), new(new(2, 6), "b", "B"), new(new(8, 2), "c", "C")];
        Assert.Equal("[REDACTED:B][REDACTED:C]", TextRedactor.Apply("0123456789", findings).Text);
    }

    [Fact]
    public void NumberedPlaceholdersFollowEqualValues()
    {
        const string Text = "192.0.2.1 192.0.2.2 192.0.2.1 ada@example.com";
        var findings = Detect(Text, new DetectionSettings()).Findings;
        Assert.Equal("[REDACTED:IP-1] [REDACTED:IP-2] [REDACTED:IP-1] [REDACTED:EMAIL-1]", TextRedactor.Apply(Text, findings, numberValues: true).Text);
    }

    [Fact]
    public void RedactionNeverSplitsACharacter()
    {
        const string Text = "a🔑b";
        foreach (var range in (TextRange[])[new(1, 1), new(2, 1), new(1, 2)])
        {
            var result = TextRedactor.Apply(Text, [new TextFinding(range, TextFinding.ManualRule, "MANUAL")]);
            Assert.Equal("a[REDACTED:MANUAL]b", result.Text);
            Assert.Equal("a[REDACTED:MANUAL]b", Encoding.UTF8.GetString(result.ToBytes()));
        }

        Assert.Equal(Text, TextRedactor.Apply(Text, [new TextFinding(new(4, 50), "manual", "X")]).Text);
    }

    [Fact]
    public void EncodingsAreRecognised()
    {
        const string Text = "käyttäjä ada@example.com\r\n用户 🔑";
        Assert.Equal(Text, LoadedText.Load(Encoding.UTF8.GetBytes(Text)).Text);
        Assert.Equal(Text, LoadedText.Load([0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(Text)]).Text);
        Assert.Equal(Text, LoadedText.Load([0xFF, 0xFE, .. Encoding.Unicode.GetBytes(Text)]).Text);
        Assert.Equal(Text, LoadedText.Load([0xFE, 0xFF, .. Encoding.BigEndianUnicode.GetBytes(Text)]).Text);
        var old = LoadedText.Load(Encoding.Latin1.GetBytes("käyttäjä"));
        Assert.Equal("käyttäjä", old.Text);
        Assert.NotNull(old.Note);
    }

    [Fact]
    public void BinaryAndDamagedTextIsRefused()
    {
        Assert.Throws<RedactionException>(() => LoadedText.Load([1, 2, 0, 3]));
        Assert.Throws<RedactionException>(() => LoadedText.Load([0xFF, 0xFE, 0x00, 0xD8]));
        Assert.Throws<RedactionException>(() => LoadedText.Load([0xFF, 0xFE, 0x41]));
    }

    [Fact]
    public void RandomTextIsHandledAndKeptOutsideFindings()
    {
        var random = new Random(3);
        string[] pieces = ["-----BEGIN ", "PRIVATE KEY-----", "-----END ", "password", "=", ":", "\"", "'", "\\", ",", "@", ".", "::", "1", "255", "a", "ä", "\ud83d", "\udd11", "\u001b[", "m", "\u200b", "\n", " ", "://", "bearer "];
        for (var round = 0; round < 3000; round++)
        {
            var text = string.Concat(Enumerable.Range(0, random.Next(1, 30)).Select(_ => pieces[random.Next(pieces.Length)]));
            var findings = Detect(text, new DetectionSettings()).Findings;
            var result = TextRedactor.Apply(text, findings);
            var kept = string.Concat(findings.Select((f, i) => (f, i)).Aggregate(
                (Position: 0, Parts: new List<string>()),
                (state, item) =>
                {
                    state.Parts.Add(text[state.Position..item.f.Range.Start]);
                    return (item.f.Range.End, state.Parts);
                },
                state => state.Parts.Append(text[state.Position..])));
            Assert.Equal(kept.Length, result.Text.Length - result.Placeholders.Sum(p => p.Length));
        }
    }

    /// <summary>Inputs that make backtracking engines take minutes.</summary>
    [Fact]
    public void HostileInputDoesNotStallTheSearch()
    {
        const int Length = 200_000;
        string[] inputs =
        [
            new string('a', Length),
            new string('1', Length),
            string.Concat(Enumerable.Repeat("a.", Length / 2)) + "@",
            string.Concat(Enumerable.Repeat("password", Length / 8)),
            "password=" + new string(',', Length),
            string.Concat(Enumerable.Repeat("-----BEGIN PRIVATE KEY-----", Length / 27)),
            string.Concat(Enumerable.Repeat("a://", Length / 4)),
            string.Concat(Enumerable.Repeat(":", Length)),
        ];
        foreach (var input in inputs)
        {
            var watch = Stopwatch.StartNew();
            var result = Detect(input, new DetectionSettings());
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), $"{input[..20]}… took {watch.Elapsed}");
            Assert.Empty(result.Warnings);
        }
    }
}
