using System.Text;
using RegentAgent.Operations;
using Xunit;

namespace RegentAgent.Operations.Tests;

public sealed class PublicIncidentTextTests
{
    public static TheoryData<string, string[]> FailClosedCredentialCases { get; } = new()
    {
        { "api%5Fkey%3Aopaque-encoded-001", ["api%5Fkey%3A", "opaque-encoded-001"] },
        { "api%5fkey%3dopaque-encoded-002", ["api%5fkey%3d", "opaque-encoded-002"] },
        { "api_key%3Aopaque-encoded-003", ["api_key%3A", "opaque-encoded-003"] },
        { "api%5Fkey:opaque-encoded-004", ["api%5Fkey", "opaque-encoded-004"] },
        { "%61pi%5Fk%65y%3Aopaque-mixed-005", ["%61pi%5Fk%65y%3A", "opaque-mixed-005"] },
        { "api%255Fkey%253Aopaque-double-006", ["api%255Fkey%253A", "opaque-double-006"] },
        { "api%5Fkey%3Aopaque-malformed-007%ZZ", ["opaque-malformed-007"] },
        { "api%5Fkey%3opaque-truncated-008", ["opaque-truncated-008"] },
        { "to%ZZken:opaque-malformed-key-009", ["opaque-malformed-key-009"] },
        { "to%6Ben%3Aopaque-token-010", ["to%6Ben%3A", "opaque-token-010"] },
        { "-----BEGIN%20PRIVATE%20KEY-----opaque-pem-011", ["-----BEGIN%20PRIVATE%20KEY-----", "opaque-pem-011"] },
        { "%41KIAIOSFODNN7EXAMPLE", ["%41KIAIOSFODNN7EXAMPLE", "AKIAIOSFODNN7EXAMPLE"] },
        {
            "-----BEGIN RSA PRIVATE KEY-----opaque-pem-012-----END RSA PRIVATE KEY-----",
            ["-----BEGIN RSA PRIVATE KEY-----", "opaque-pem-012"]
        },
        {
            "-----BEGIN OPENSSH PRIVATE KEY-----\nopaque-pem-013\n-----END OPENSSH PRIVATE KEY-----",
            ["-----BEGIN OPENSSH PRIVATE KEY-----", "opaque-pem-013"]
        },
        { "ASIAQWERTYUIOP123456", ["ASIAQWERTYUIOP123456"] },
        { PercentEncodeEveryByte("token: [redacted]super-secret"), ["super-secret"] },
        { PercentEncodeEveryByte("password: [redacted] super-secret"), ["super-secret"] },
        { PercentEncodeEveryByte("token: [redacted], super-secret"), ["super-secret"] }
    };

    public static TheoryData<string> WhitespaceVariedPemMarkerCases { get; } = new()
    {
        "-----BEGIN  PRIVATE  KEY-----QZ73QX",
        "----- BEGIN PRIVATE KEY-----QZ73QX",
        "-----BE GIN PRIVATE KEY-----QZ73QX",
        "-----B E G I N PRIVATE KEY-----QZ73QX",
        "-----B\tE\nG\rI N-----QZ73QX",
        "－－－－－BEGIN PRIVATE KEY－－－－－QZ73QX",
        "－－－－－ ＢＥＧＩＮ ＰＲＩＶＡＴＥ ＫＥＹ－－－－－QZ73QX",
        "‐‐‐‐‐BEGIN PRIVATE KEY‐‐‐‐‐QZ73QX",
        "‑‑‑‑‑BEGIN PRIVATE KEY‑‑‑‑‑QZ73QX",
        "−−−−−BEGIN PRIVATE KEY−−−−−QZ73QX",
        "-----BEGIN PRIVATE KEY QZ73QX",
        "-----BEGIN\tPRIVATE KEY-----QZ73QX",
        "-----BEGIN\nPRIVATE KEY-----QZ73QX",
        "-----BEGIN\r\nPRIVATE KEY-----QZ73QX",
        "-----BEGIN RSA\tPRIVATE\nKEY-----QZ73QX",
        "-----BEGIN PRIVATE KEY--QZ73QX",
        "-----BEGIN PRIVATE KEY",
        "-----BE GIN",
        "－－－－－ＢＥＧＩＮ",
        "-----BEGIN"
    };

    public static TheoryData<string> CanonicalizedDetectorCases { get; } = CreateCanonicalizedDetectorCases();

    public static TheoryData<string> MalformedPercentKeyShapeCases { get; } = new()
    {
        "to%ZZ ken: SECRET",
        "to%ZZ/ken: SECRET",
        "to%" + new string('Z', 17) + "ken: SECRET",
        "to%" + new string('Z', 32) + "ken: SECRET",
        "to%ZZ" + new string('/', 17) + "ken: SECRET",
        "to%ZZ" + new string(' ', 17) + "ken: SECRET",
        "ｔｏ%" + new string('Z', 17) + "ken：SECRET",
        "tо%" + new string('Z', 32) + "ken：SECRET",
        "ｔｏ%ZZｋｅｎ：SECRET",
        "tо%ZZ ken: SECRET",
        "to%ZZ／ken：SECRET",
        "to%ZZ/*comment*/ken: SECRET",
        "to%ZZ//comment\nken: SECRET",
        "to%ZZ#comment\nken: SECRET",
        "to%" + new string('Z', 17) + "／＊comment＊／ken：SECRET",
        "to%" + new string('Z', 32) + "//comment\nken：SECRET",
        "to%" + new string('Z', 17) + "＃comment\nken：SECRET"
    };

    public static TheoryData<string, string> MalformedPercentKeyCases { get; } = new()
    {
        { "api%JUNKkey: opaque-api-junk", "opaque-api-junk" },
        { "to%XYZken: opaque-token-junk", "opaque-token-junk" },
        { "to%u006Ben: opaque-token-unicode", "opaque-token-unicode" },
        { "to%u200Bken: opaque-token-zero-width", "opaque-token-zero-width" },
        { "to%U0000006Ben: opaque-token-long-unicode", "opaque-token-long-unicode" },
        { "to%u{6B}ken: opaque-token-braced-unicode", "opaque-token-braced-unicode" },
        { "to%x6Ben: opaque-token-hex", "opaque-token-hex" }
    };

    public static TheoryData<string, string[]> CommentAndLeadingEscapeAssignmentCases { get; } =
        CreateCommentAndLeadingEscapeAssignmentCases();

    public static TheoryData<string, string[]> ResidualCommentAssignmentCases { get; } =
        CreateResidualCommentAssignmentCases();

    public static TheoryData<string, string[]> FailClosedCommentAssignmentCases { get; } =
        CreateFailClosedCommentAssignmentCases();

    public static TheoryData<string, string[]> AfterCommentSeparatorAssignmentCases { get; } =
        CreateAfterCommentSeparatorAssignmentCases();

    public static TheoryData<string, string[]> UnquotedMultiwordSensitiveAssignmentCases { get; } =
        CreateUnquotedMultiwordSensitiveAssignmentCases();

    public static TheoryData<string, string[]> QuotedFirstMultiwordCredentialCases { get; } =
        CreateQuotedFirstMultiwordCredentialCases();

    public static TheoryData<string, string[]> SpacedSensitiveKeyCases { get; } =
        CreateSpacedSensitiveKeyCases();

    public static TheoryData<string, string[]> PublicUrlRedactionCases { get; } = new()
    {
        { "127.0.0.1", ["127.0.0.1"] },
        { "127.0.0.1:8080/private|internal", ["127.0.0.1", "private", "internal"] },
        { "2130706433:8080/private|internal", ["2130706433", "private", "internal"] },
        { "0x7f000001/private&foo", ["0x7f000001", "private", "foo"] },
        { "//service:8080/private|internal", ["service", "private", "internal"] },
        { "//2130706433/private|internal", ["2130706433", "private", "internal"] },
        { "127.0.0.1:8080/private", ["127.0.0.1:8080/private"] },
        { "127.0.0.1/private", ["127.0.0.1/private"] },
        { "127.0.0.1:8080", ["127.0.0.1:8080"] },
        { "127.0.0.1%eth0", ["127.0.0.1%eth0"] },
        { "127.0.0.1%1", ["127.0.0.1%1"] },
        { "127.0.0.1%eth0:8080/private", ["127.0.0.1%eth0:8080/private"] },
        { "127.0.0.1%1/private", ["127.0.0.1%1/private"] },
        { "127.0.0.1%25eth0:8080/private", ["127.0.0.1%25eth0:8080/private"] },
        { "2130706433:8080/private", ["2130706433:8080/private"] },
        { "2130706433/private", ["2130706433/private"] },
        { "0x7f000001:8080/private", ["0x7f000001:8080/private"] },
        { "0x7f000001/private", ["0x7f000001/private"] },
        { "::1", ["::1"] },
        { "[::1]", ["[::1]"] },
        { "[::1]:8080/private", ["[::1]:8080/private"] },
        { "[::1]/private", ["[::1]/private"] },
        { "[::1]:8080", ["[::1]:8080"] },
        { "[fe80::1%eth0]:8080/private", ["[fe80::1%eth0]:8080/private"] },
        { "[fe80::1%25eth0]/private", ["[fe80::1%25eth0]/private"] },
        { "javascript:alert(1)", ["javascript:alert(1)"] },
        { "tel:+1-555-0100", ["tel:+1-555-0100"] },
        { "urn:isbn:9781451673219", ["urn:isbn:9781451673219"] },
        { "x-custom:opaque-value", ["x-custom:opaque-value"] },
        { "x-custom:123", ["x-custom:123"] },
        { "x-custom:50%", ["x-custom:50%"] },
        { "x-custom:/*internal-secret*/", ["x-custom:/*internal-secret*/"] },
        { "mailto:/*opaque-value*/", ["mailto:/*opaque-value*/"] },
        { "//service", ["//service"] },
        { "//service/private", ["//service/private"] },
        { "//2130706433", ["//2130706433"] },
        { "//0x7f000001", ["//0x7f000001"] },
        { "//127", ["//127"] },
        { "//0177", ["//0177"] },
        { "127:8080/private", ["127:8080/private"] },
        { "0177:8080/private", ["0177:8080/private"] },
        { "127:8080", ["127:8080"] },
        { "0177:8080", ["0177:8080"] }
    };

    public static TheoryData<string, string[]> PublicEndpointUrlBoundaryCases { get; } = new()
    {
        { "—//service", ["//service"] },
        { "（//service", ["//service"] },
        { "|//service", ["//service"] },
        { "?//service", ["//service"] },
        { "#//service", ["//service"] },
        { "&//service", ["//service"] },
        { "？//service", ["//service"] },
        { "、//service", ["//service"] },
        { "😀//service", ["//service"] },
        { "（//service）", ["//service"] },
        { "|127.0.0.1", ["127.0.0.1"] },
        { "?127.0.0.1", ["127.0.0.1"] },
        { "#127.0.0.1", ["127.0.0.1"] },
        { "&127.0.0.1", ["127.0.0.1"] },
        { "？127.0.0.1", ["127.0.0.1"] }
    };

    public static TheoryData<string, string[]> PublicUrlBoundaryCases { get; } = new()
    {
        { "—//service", ["—[link removed]"] },
        { "（//service", ["（[link removed]"] },
        { "|//service", ["|[link removed]"] },
        { "?//service", ["?[link removed]"] },
        { "#//service", ["#[link removed]"] },
        { "&//service", ["&[link removed]"] },
        { "？//service", ["？[link removed]"] },
        { "、//service", ["、[link removed]"] },
        { "😀//service", ["😀[link removed]"] },
        { "（//service）", ["（[link removed]）"] },
        { "|127.0.0.1", ["|[link removed]"] },
        { "?127.0.0.1", ["?[link removed]"] },
        { "#127.0.0.1", ["#[link removed]"] },
        { "&127.0.0.1", ["&[link removed]"] },
        { "？127.0.0.1", ["？[link removed]"] }
    };

    public static TheoryData<string, string> BearerAssignmentCases { get; } = new()
    {
        { "bearer : SECRET", "[redacted]" },
        { "Use Bearer token: SECRET", "Use [redacted]" },
        { "Use Bearer password = SECRET", "Use [redacted]" },
        { "Use Bearer token = SECRET", "Use [redacted]" },
        { "Use Bearer api key: SECRET", "Use [redacted]" },
        { "Use Bearer opaque-secret", "Use [redacted]" },
        { "Bearer {\"token\":\"SECRET\"}", "[redacted]" },
        { "Bearer {token: SECRET}", "[redacted]" },
        { "Bearer (password = SECRET)", "[redacted]" },
        { "Bearer [api_key: SECRET]", "[redacted]" },
        { "Bearer <token=SECRET>", "[redacted]" },
        { "Bearer /*comment*/ token: SECRET", "[redacted]" },
        { "Bearer //comment token: SECRET", "[redacted]" },
        { "Bearer #comment token: SECRET", "[redacted]" },
        { "Use Bearer {token: SECRET}", "Use [redacted]" },
        { "Use Bearer /*comment*/ token: SECRET", "Use [redacted]" },
        { "Bearer /*comment*/ SECRET", "[redacted]" },
        { "Bearer /*comment*/ \"SECRET\"", "[redacted]" },
        { "Bearer //comment SECRET", "[redacted]" },
        { "Bearer #comment SECRET", "[redacted]" },
        { "Bearer [\"alpha\", \"beta\"] SECRET", "[redacted]" },
        { "Bearer {\"alpha\": \"beta\"} SECRET", "[redacted]" },
        { "Bearer (alpha beta) SECRET", "[redacted]" },
        { "Bearer [alpha beta] SECRET", "[redacted]" },
        { "Bearer <alpha beta> SECRET", "[redacted]" },
        { "Bearer [\"alpha\"] \"SECRET\"", "[redacted]" },
        { "Bearer \\\"SECRET\\\", tail-secret", "[redacted]" },
        { "Bearer \\\"SECRET\\\"; tail-secret", "[redacted]" },
        { "Bearer \\\"SECRET\\\"] tail-secret", "[redacted]" },
        { "Use Bearer /*comment*/ SECRET", "Use [redacted]" },
        { "Use Bearer [\"alpha\", \"beta\"] SECRET", "Use [redacted]" },
        { "Use Bearer \\\"SECRET\\\", tail-secret", "Use [redacted]" }
    };

    public static TheoryData<string, string[]> EscapedQuoteCredentialCases { get; } = new()
    {
        { "Bearer abc\"def, tail-secret", ["tail-secret"] },
        { "Bearer abc'def, tail-secret", ["tail-secret"] },
        { "Bearer abc\"def; tail-secret", ["tail-secret"] },
        { "Bearer abc'def; tail-secret", ["tail-secret"] },
        { "Bearer abc\\\"def, tail-secret", ["tail-secret"] },
        { "Bearer abc\\'def, tail-secret", ["tail-secret"] },
        { "Bearer abc\\u0022def, tail-secret", ["tail-secret"] },
        { "Bearer abc\\u0027def, tail-secret", ["tail-secret"] },
        { "Bearer abc\\u005cdef, tail-secret", ["tail-secret"] },
        { "Bearer /*comment*/ abc\\\"def; tail-secret", ["tail-secret"] },
        { "Bearer {\"x\":\"a\\\"b\"} tail-secret", ["tail-secret"] },
        { "Bearer {\"x\":\"a\\u0022b\"} tail-secret", ["tail-secret"] },
        { "token: {\"x\":\"a\\\"b\"} tail-secret", ["tail-secret"] },
        { "token: {\"x\":\"a\\u0022b\"} tail-secret", ["tail-secret"] },
        { "token: /*comment*/ {\"x\":\"a\\\"b\"} ; tail-secret", ["tail-secret"] }
    };

    public static TheoryData<string, string[]> SensitiveBalancedValueCases { get; } = new()
    {
        { "token: { /* } */ \"SECRET\" }", ["SECRET"] },
        { "token: { // }\n \"SECRET\" }", ["SECRET"] },
        { "token: { # }\n \"SECRET\" }", ["SECRET"] },
        { "token: {\"x\":\"QZ73QX\"} tail-secret", ["QZ73QX", "tail-secret"] },
        { "token: [\"QZ73QX\"] tail-secret", ["QZ73QX", "tail-secret"] },
        { "token: {\"x\":\"a\\\"b\"} tail-secret", ["tail-secret"] },
        { "token: {\"x\":\"a\\u0022b\"} tail-secret", ["tail-secret"] },
        { "password: [ /* ] */ \"SECRET\\\"fragment\" ] tail-secret", ["SECRET", "fragment", "tail-secret"] }
    };

    public static TheoryData<string, string[]> UnterminatedSensitiveCommentCases { get; } = new()
    {
        { "token/*unclosed comment QZ73QX", ["QZ73QX"] },
        { "password #unclosed comment QZ73QX", ["QZ73QX"] },
        { "apiKey//unclosed comment QZ73QX", ["QZ73QX"] },
        { "refreshToken /*unclosed comment QZ73QX", ["QZ73QX"] }
    };

    public static TheoryData<string, string[]> BearerStructuredCredentialCases { get; } = new()
    {
        { "Bearer /*comment*/ SECRET", ["SECRET"] },
        { "Bearer } SECRET", ["SECRET"] },
        { "Bearer ] SECRET", ["SECRET"] },
        { "Bearer ) SECRET", ["SECRET"] },
        { "Bearer > SECRET", ["SECRET"] },
        { "Bearer , SECRET", ["SECRET"] },
        { "Bearer ; SECRET", ["SECRET"] },
        { "Bearer ｝ SECRET", ["SECRET"] },
        { "Bearer ， SECRET", ["SECRET"] },
        { "Bearer //comment\nSECRET", ["SECRET"] },
        { "Bearer #comment\nSECRET", ["SECRET"] },
        { "Bearer ／＊comment＊／ SECRET", ["SECRET"] },
        { "Bearer ／／comment\nSECRET", ["SECRET"] },
        { "Bearer ＃comment\nSECRET", ["SECRET"] },
        { "Bearer {\n  \"alpha\": \"beta\"\n}\nSECRET", ["SECRET"] },
        { "Bearer [\"alpha\", {\"beta\": [\"gamma\"]}] SECRET", ["SECRET"] },
        { "Bearer (alpha (beta) gamma) SECRET", ["SECRET"] },
        { "Bearer <alpha [beta] gamma> SECRET", ["SECRET"] },
        { "Bearer ｛\"alpha\": \"beta\"｝ SECRET", ["SECRET"] },
        { "Bearer ［\"alpha\", \"beta\"］ SECRET", ["SECRET"] },
        { "Bearer （alpha beta） SECRET", ["SECRET"] },
        { "Bearer ＜alpha beta＞ SECRET", ["SECRET"] },
        { "Bearer ｛\"alpha\": \"beta\"｝ ＂SECRET＂ tail-secret", ["SECRET", "tail-secret"] },
        { "Bearer /*comment*/ SECRET tail-secret", ["SECRET", "tail-secret"] },
        { "Bearer /*comment*/ \"SECRET\" tail-secret", ["SECRET", "tail-secret"] },
        { "Bearer [\"alpha\"] \"SECRET\" tail-secret", ["SECRET", "tail-secret"] },
        { "Bearer /*comment*/ ['alpha'] 'SECRET' tail-secret", ["SECRET", "tail-secret"] },
        { "Bearer /*comment*/ [\"alpha\"] \"SECRET\"", ["SECRET"] },
        { "Bearer [foo] \\\"SECRET\\\", tail-secret", ["SECRET", "tail-secret"] },
        { "Bearer /*comment*/ [\"alpha\", {\"beta\": \"gamma\"}] SECRET", ["SECRET"] },
        { "Bearer //comment\n[\"alpha\", \"beta\"]\nSECRET", ["SECRET"] },
        { "Bearer #comment\n{\"alpha\": \"beta\"}\nSECRET", ["SECRET"] },
        { "Bearer {\n  \"alpha\": \"beta\",\n  \"nested\": {\n    \"gamma\": \"delta\"\n  }\n}\nSECRET", ["SECRET"] },
        { "Bearer (alpha (beta) gamma) \"SECRET\"", ["SECRET"] },
        { "Bearer [alpha beta] 'SECRET'", ["SECRET"] },
        { "Bearer <alpha beta> \"SECRET\"", ["SECRET"] },
        { "Bearer /*comment*/ ['alpha'] 'SECRET'", ["SECRET"] },
        { "Bearer /*comment*/ \\\"SECRET\\\", tail-secret", ["SECRET", "tail-secret"] },
        { "Bearer [foo] \\\"SECRET\\\"; tail-secret", ["SECRET", "tail-secret"] },
        { "Bearer [foo] \\\"SECRET\\\"] tail-secret", ["SECRET", "tail-secret"] },
        { "Bearer [foo] \\\"SECRET\\\") tail-secret", ["SECRET", "tail-secret"] },
        { "Bearer [foo] \\\"SECRET\\\"} tail-secret", ["SECRET", "tail-secret"] },
        { "Bearer ／＊comment＊／ ｛\"alpha\": \"beta\"｝ ＂SECRET＂ tail-secret", ["SECRET", "tail-secret"] },
        { """Bearer {"x":"a\"b"} SECRET; tail-secret""", ["SECRET", "tail-secret"] },
        { "Bearer {\n  \"x\": \"a\\\"b\"\n}\nSECRET; tail-secret", ["SECRET", "tail-secret"] },
        { """Bearer ["a\"b"] SECRET; tail-secret""", ["SECRET", "tail-secret"] },
        { """Bearer /* "quoted" */ {"x":"a\"b"} SECRET; tail-secret""", ["SECRET", "tail-secret"] },
        { """Bearer /* \"comment\" */ SECRET; tail-secret""", ["SECRET", "tail-secret"] },
        { """Bearer {"x":"y"} "a\"b"; tail-secret""", ["SECRET", "tail-secret"] },
        { """Bearer [{"x":"a\"b"}] /* comment */ SECRET; tail-secret""", ["SECRET", "tail-secret"] },
        { "Bearer [foo] abc\\\"def, tail-secret", ["tail-secret"] },
        { "Bearer [foo] abc\\u0022def; tail-secret", ["tail-secret"] },
        { "Bearer [foo] abc\\x22def] tail-secret", ["tail-secret"] },
        { "Bearer [foo] abc＼＂def, tail-secret", ["tail-secret"] },
        { "Bearer [foo] abc＼＇def; tail-secret", ["tail-secret"] },
        { "Bearer [foo] abc＼ｕ００２２def] tail-secret", ["tail-secret"] },
        { "Bearer ﹙alpha beta﹚ SECRET", ["SECRET"] },
        { "Bearer ﹛\"alpha\": \"beta\"﹜ SECRET", ["SECRET"] },
        { "Bearer ﹝alpha﹞ SECRET", ["SECRET"] },
        { "Bearer ﹤alpha beta﹥ SECRET", ["SECRET"] },
        { "Bearer ﹔ SECRET", ["SECRET"] },
        { "Bearer ﹐ SECRET", ["SECRET"] }
    };

    public static TheoryData<string> AmbiguousUserinfoCases { get; } = new()
    {
        "üser@example.test",
        "user@bücher.example",
        "o'brien@example.test",
        "user@example.123",
        "user@xn--bcher-kva.example",
        "user@example.c",
        "user=name@example.test",
        "user,name@example.test",
        "user;name@example.test",
        "üser=name@example.test",
        "üser,name@example.test",
        "üser=name＠example.test",
        "用户,name@example.test",
        "用户;name@example.test",
        "用户=name﹫example.test",
        "user=name＠example.test",
        "üser:pass@example.test",
        "üser;name@example.test",
        "用户:pass@example.test",
        "用户=name@example.test",
        "éuser=name@example.test",
        "user=naïve@example.test",
        "user=用户@example.test",
        "=user@example.test",
        ",user@example.test",
        ";user@example.test",
        "=üser@example.test",
        ",üser@example.test",
        ";üser@example.test"
    };

    public static TheoryData<string> UnicodeCredentialCases { get; } = new()
    {
        "ｔｏｋｅｎ：opaque-fullwidth-token",
        "ａｐｉ＿ｋｅｙ: opaque-fullwidth-api",
        "ａｐｉ ｋｅｙ: opaque-fullwidth-spaced-api",
        "tо ken: opaque-mixed-spaced-token",
        "Ｂｅａｒｅｒ opaque-fullwidth-bearer",
        "tоken: opaque-mixed-token",
        "pаssword: opaque-mixed-password",
        "Βearer opaque-greek-bearer",
        "Bearеr opaque-cyrillic-bearer",
        "Беарер opaque-pure-cyrillic-bearer",
        "Βεαρερ opaque-pure-greek-bearer",
        "Բեարեր opaque-pure-armenian-bearer",
        "Bеарер opaque-mixed-cyrillic-bearer",
        "Béarer opaque-accented-bearer",
        "Bеa壹er opaque-mixed-unmapped-bearer",
        "токен: opaque-pure-cyrillic-token",
        "ékey: opaque-accented-key",
        "keyé: opaque-suffixed-key",
        "éauth: opaque-accented-auth",
        "密码: opaque-native-key",
        "密码：ｏｐａｑｕｅ－ｎａｔｉｖｅ－ｋｅｙ",
        "\"ｔｏｋｅｎ\": opaque-quoted-fullwidth-token",
        "＂ｔｏｋｅｎ＂：opaque-fullwidth-quoted-token",
        "＇ｔｏｋｅｎ＇＝opaque-fullwidth-single-quoted-token",
        "ｔｏｋｅｎ＝opaque-fullwidth-equals-token",
        "ａｐｉ－ｋｅｙ：opaque-fullwidth-hyphen-api",
        "ａｐｉ．ｋｅｙ：opaque-fullwidth-dot-api",
        "api＿key：opaque-fullwidth-underscore-api",
        "'ｔｏｋｅｎ'：opaque-single-quoted-fullwidth-token",
        "ｔｏｋｅｎ/*comment*/：opaque-fullwidth-comment-token",
        "ｔｏｋｅｎ//comment\n：opaque-fullwidth-line-comment-token",
        "ｔｏｋｅｎ#comment\n：opaque-fullwidth-hash-comment-token",
        "tоken/*comment*/：opaque-mixed-comment-token",
        "tоken//comment\n：opaque-mixed-line-comment-token",
        "ｔｏｋｅｎ：＂opaque-fullwidth-quoted-value＂",
        "Ｂｅａｒｅｒ　/*comment*/ opaque-fullwidth-space-bearer",
        "tōken: opaque-accented-token",
        "sécret: opaque-accented-secret",
        "passwordé: opaque-suffixed-password",
        "tokené: opaque-suffixed-token",
        "authorizationé: opaque-suffixed-authorization",
        "crédential: opaque-accented-credential",
        "密码token: opaque-mixed-native-token",
        "to/*comment*/ｋｅｎ：opaque-split-fullwidth-token",
        "to/*comment*/kеn: opaque-split-mixed-token",
        "api/*comment*/＿key：opaque-split-fullwidth-api",
        "pass/*comment*/ｗｏｒｄ：opaque-split-fullwidth-password",
        "\"to/*comment*/ｋｅｎ\"：opaque-quoted-split-fullwidth-token",
        "Be\u0301arer opaque-decomposed-bearer",
        "toke\u0301: opaque-decomposed-key",
        "to\u0308ken: opaque-decomposed-key",
        "to‐ken: opaque-unicode-dash-key",
        "api‐key: opaque-unicode-dash-api-key",
        "ｔｏｋｅｎ﹕opaque-small-colon-token",
        "ａｐｉ＿ｋｅｙ﹦opaque-small-equals-api"
    };

    public static TheoryData<string> ConfusableEmailCases { get; } = new()
    {
        "user＠example.test",
        "user﹫example.test",
        "ｕｓｅｒ＠ｅｘａｍｐｌｅ．ｔｅｓｔ",
        "ｕｓｅｒ﹫ｅｘａｍｐｌｅ．ｔｅｓｔ",
        "user＠example",
        "user＠localhost",
        "user,name＠example.test",
        "user;name＠example.test",
        "user＠example.test, tail-secret",
        "user＠example.test; tail-secret"
    };

    public static TheoryData<string, string[]> PublicEncodedUrlCases { get; } = new()
    {
        { PercentEncodeEveryByte("127.0.0.1"), ["127.0.0.1"] },
        { PercentEncodeEveryByte("[::1]:8080/private"), ["[::1]:8080/private"] },
        { PercentEncodeEveryByte("[fe80::1%eth0]:8080/private"), ["[fe80::1%eth0]:8080/private"] },
        { PercentEncodeEveryByte("x-custom:123"), ["x-custom:123"] },
        { PercentEncodeEveryByte("x-custom:50%"), ["x-custom:50%"] },
        { PercentEncodeEveryByte("x-custom:/*internal-secret*/"), ["x-custom:/*internal-secret*/"] },
        { PercentEncodeEveryByte("mailto:/*opaque-value*/"), ["mailto:/*opaque-value*/"] },
        { PercentEncodeEveryByte("//service"), ["//service"] },
        { "%2F%2F127/private", ["//127/private", "127/private", "private"] },
        { "127%2Fprivate", ["127", "private"] },
        { "?%2F%2F127", ["?//127", "127"] },
        { "#%2F%2F0177", ["#//0177", "0177"] },
        { "&%2F%2Fservice", ["&//service", "service"] },
        { PercentEncodeEveryByte("//service\nTrailing prose"), ["//service"] },
        { PercentEncodeEveryByte("//service\rTrailing prose"), ["//service"] },
        { PercentEncodeEveryByte("//service\r\nTrailing prose"), ["//service"] },
        { PercentEncodeEveryByte("//service\u0085Trailing prose"), ["//service"] },
        { PercentEncodeEveryByte("//service\u2028Trailing prose"), ["//service"] },
        { PercentEncodeEveryByte("//service\u2029Trailing prose"), ["//service"] },
        { PercentEncodeEveryByte("127.0.0.1%eth0:8080/private"), ["127.0.0.1%eth0"] },
        { PercentEncodeEveryByte("127.0.0.1%1/private"), ["127.0.0.1%1"] },
        { PercentEncodeEveryByte("2130706433:8080/private"), ["2130706433"] },
        { PercentEncodeEveryByte("0x7f000001:8080/private"), ["0x7f000001"] },
        { PercentEncodeEveryByte("2001:db8::1"), ["2001:db8::1"] }
    };

    public static TheoryData<string, string[]> PublicAmbiguousUriCases { get; } = new()
    {
        { "javascript:\\alert(1)", ["javascript", "alert(1)"] },
        { "x-custom:opaque\\value", ["x-custom", "opaque", "value"] },
        { "user:pass@example.test", ["user:pass", "example.test"] },
        { "2001:db8::1", ["2001:db8::1"] },
        { "2001:db8::1/private", ["2001:db8::1", "private"] },
        { "fe80::1%eth0", ["fe80::1%eth0"] },
        { "127.0.0.1?private", ["127.0.0.1", "private"] },
        { "127.0.0.1#private", ["127.0.0.1", "private"] },
        { "127.0.0.1\\private", ["127.0.0.1", "private"] },
        { "127.0.0.1@service", ["127.0.0.1", "service"] },
        { "127.0.0.1%eth0?private", ["127.0.0.1", "private"] },
        { "127.0.0.1%eth0#private", ["127.0.0.1", "private"] },
        { "127.0.0.1%eth0\\private", ["127.0.0.1", "private"] },
        { "127.0.0.1%eth0@service", ["127.0.0.1", "service"] },
        { "user@127.0.0.1", ["user@127.0.0.1", "127.0.0.1"] },
        { "user@service", ["user@service"] },
        { "user@localhost", ["user@localhost"] },
        { "user%40127.0.0.1", ["user@127.0.0.1", "127.0.0.1"] },
        { "?\\\\service\\private", ["service"] },
        { "#\\\\127.0.0.1\\private", ["127.0.0.1"] },
        { "&\\\\service\\private", ["service"] }
    };

    public static TheoryData<string, string[]> PublicUrlLexicalSuffixCases { get; } = new()
    {
        { "127.0.0.1|internal", ["127.0.0.1", "internal"] },
        { "127.0.0.1&foo", ["127.0.0.1", "foo"] },
        { "127.0.0.1,internal", ["127.0.0.1", "internal"] },
        { "127.0.0.1;internal", ["127.0.0.1", "internal"] },
        { "127.0.0.1!internal", ["127.0.0.1", "internal"] },
        { "127.0.0.1=internal", ["127.0.0.1", "internal"] },
        { "127.0.0.1。internal", ["127.0.0.1", "internal"] },
        { "127.0.0.1、internal", ["127.0.0.1", "internal"] },
        { "127.0.0.1｜internal", ["127.0.0.1", "internal"] },
        { "2130706433|internal", ["2130706433", "internal"] },
        { "0x7f000001&foo", ["0x7f000001", "foo"] },
        { "0177;internal", ["0177", "internal"] },
        { "127.0.0.1:8080|internal", ["127.0.0.1", "internal"] },
        { "//service|internal", ["service", "internal"] },
        { "//service&foo", ["service", "foo"] },
        { "//service,internal", ["service", "internal"] },
        { "//service;internal", ["service", "internal"] },
        { "//service!internal", ["service", "internal"] },
        { "//service=internal", ["service", "internal"] },
        { "//service。internal", ["service", "internal"] },
        { "//service、internal", ["service", "internal"] },
        { "//service＆foo", ["service", "foo"] },
        { "//service:8080|internal", ["service", "internal"] },
        { "//2130706433|internal", ["2130706433", "internal"] },
        { "//0x7f000001&foo", ["0x7f000001", "foo"] },
        { "//service%ZZprivate", ["service", "private"] },
        { "//service%", ["service"] },
        { "//service:abc", ["service"] },
        { "db.internal|private", ["db.internal", "private"] },
        { "localhost,private", ["localhost", "private"] },
        { "db.internal&private", ["db.internal", "private"] },
        { "localhost;private", ["localhost", "private"] },
        { "db.internal=private", ["db.internal", "private"] },
        { "localhost|private", ["localhost", "private"] },
        { "db.internal。private", ["db.internal", "private"] },
        { "localhost、private", ["localhost", "private"] },
        { "db.internal｜private", ["db.internal", "private"] },
        { "localhost＆private", ["localhost", "private"] }
    };

    public static TheoryData<string, string[]> NativeUnicodeAssignmentCases { get; } = new()
    {
        { "密码：秘密", ["秘密"] },
        { "密码：秘密。", ["秘密"] },
        { "пароль: секрет", ["секрет"] },
        { "токен: секрет", ["секрет"] },
        { PercentEncodeEveryByte("密码：秘密"), ["秘密"] },
        { PercentEncodeEveryByte("пароль: секрет"), ["секрет"] },
        { PercentEncodeEveryByte("токен: секрет"), ["секрет"] }
    };

    public static TheoryData<string, string[]> NativeScriptCredentialCases { get; } = new()
    {
        { "パスワード: 秘密。", ["秘密"] },
        { "合言葉: 秘密。", ["秘密"] },
        { "비밀번호: 비밀。", ["비밀"] },
        { "كلمة المرور: سر.", ["سر"] },
        { "סיסמה: סוד.", ["סוד"] },
        { "contraseña: secreto.", ["secreto"] },
        { "lösenord: hemligt.", ["hemligt"] },
        { "пароль: секрет.", ["секрет"] }
    };

    public static TheoryData<string> SafeRussianProseCases { get; } = new()
    {
        "Сервис работает нормально.",
        "Статус: сервис работает нормально.",
        "Состояние: всё работает штатно.",
        "Сервис: работает нормально."
    };

    public static TheoryData<string, string> CompleteBareAuthorityCases { get; } = new()
    {
        { "db.internal", "[link removed]" },
        { "localhost", "[link removed]" },
        { "bücher.example", "[link removed]" },
        { "例子.测试", "[link removed]" },
        { "bücher.example/private", "[link removed]" },
        { "例子.测试/private", "[link removed]" },
        { "See db.internal for details.", "See [link removed] for details." },
        { "The bücher.example service is healthy.", "The [link removed] service is healthy." },
        { "Contact localhost.", "Contact [link removed]." },
        { "Contact localhost, please retry.", "Contact [link removed], please retry." },
        { "Contact localhost;", "Contact [link removed];" },
        { "Database db.internal:5432/app is unavailable.", "Database [link removed] is unavailable." },
        { "1db.internal", "[link removed]" },
        { "db.internal1", "[link removed]" },
        { "1db.123", "[link removed]" },
        { "1db.internal?q=secret", PublicIncidentText.MissingImpactMessage },
        { "db.internal1?q=secret", PublicIncidentText.MissingImpactMessage },
        { "1db.internal.?q=secret", PublicIncidentText.MissingImpactMessage },
        { "db.internal1.#fragment", PublicIncidentText.MissingImpactMessage },
        { "1db.internal#fragment", PublicIncidentText.MissingImpactMessage },
        { "db.internal1#fragment", PublicIncidentText.MissingImpactMessage },
        { "1db.internal:5432/app", "[link removed]" },
        { "db.internal1:5432/app", "[link removed]" },
        { "1db.internal/path", "[link removed]" },
        { "db.internal1/path", "[link removed]" },
        { "Contact 1db.internal.", "Contact [link removed]." },
        { "Contact db.internal1.", "Contact [link removed]." },
        { "Contact 1db.internal, please retry.", "Contact [link removed], please retry." },
        { "Contact db.internal1;", "Contact [link removed];" },
        { "Database 1db.internal。", "Database [link removed]。" },
        { "Database db.internal1｡", "Database [link removed]｡" },
        { "user@1db.internal", "[redacted]" },
        { "user@db.internal1", PublicIncidentText.MissingImpactMessage }
    };

    public static TheoryData<string, string> IdnaDotSeparatorBareAuthorityCases { get; } = new()
    {
        { "db。internal", "[link removed]" },
        { "db．internal", "[link removed]" },
        { "db｡internal", "[link removed]" },
        { "bücher。example", "[link removed]" },
        { "例子。测试", "[link removed]" },
        { "db。internal/path", "[link removed]" },
        { "db。internal?query", PublicIncidentText.MissingImpactMessage },
        { "db．internal/path", "[link removed]" },
        { "db．internal?query", PublicIncidentText.MissingImpactMessage },
        { "db｡internal/path", "[link removed]" },
        { "db｡internal?query", PublicIncidentText.MissingImpactMessage },
        { "bücher。example/path", "[link removed]" },
        { "bücher。example?query", PublicIncidentText.MissingImpactMessage },
        { "例子。测试/path", "[link removed]" },
        { "例子。测试?query", PublicIncidentText.MissingImpactMessage },
        { "db。internal:5432/path", "[link removed]" },
        { "db．internal:5432/path", "[link removed]" },
        { "db｡internal:5432/path", "[link removed]" },
        { "bücher。example:5432/path", "[link removed]" },
        { "例子。测试:5432/path", "[link removed]" },
        { "Database db.internal。", "Database [link removed]。" },
        { "Database db。internal。", "Database [link removed]。" },
        { "Database db．internal．", "Database [link removed]．" },
        { "Database db｡internal｡", "Database [link removed]｡" },
        { "Contact db。internal, please retry.", "Contact [link removed], please retry." },
        { "Contact db．internal;", "Contact [link removed];" },
        { "Contact db｡internal!", "Contact [link removed]!" },
        { "1db。internal", "[link removed]" },
        { "1db．internal?q=secret", PublicIncidentText.MissingImpactMessage },
        { "1db｡internal.", "[link removed]." },
        { "db。internal1", "[link removed]" },
        { "db。123", "[link removed]" },
        { "db．internal1#fragment", PublicIncidentText.MissingImpactMessage },
        { "db｡internal1:5432/app", "[link removed]" },
        { "1db。internal/path", "[link removed]" },
        { "1db．internal#fragment", PublicIncidentText.MissingImpactMessage },
        { "1db｡internal:5432/app", "[link removed]" },
        { "Contact 1db。internal。", "Contact [link removed]。" },
        { "Contact db。internal1｡", "Contact [link removed]｡" }
    };

    public static TheoryData<string, string> OneDotLeaderAndSmallFullStopCases { get; } =
        CreateOneDotLeaderAndSmallFullStopCases();

    public static TheoryData<string, string> NumericFinalLabelBareAuthorityCases { get; } =
        CreateNumericFinalLabelBareAuthorityCases();

    public static TheoryData<string> NumericFinalLabelProseCases { get; } = CreateNumericFinalLabelProseCases();

    public static TheoryData<string, string> TrailingRootDotStructuredAuthorityCases { get; } =
        CreateTrailingRootDotStructuredAuthorityCases();

    private static TheoryData<string, string> CreateTrailingRootDotStructuredAuthorityCases()
    {
        var cases = new TheoryData<string, string>();
        string[] hosts = ["db.1", "db.1.2", "v1.2.3", "db.internal"];
        string[] dotSeparators = [".", "。", "．", "｡", "\u2024", "\uFE52"];
        (string Continuation, string Expected)[] continuations =
        [
            (":5432/private", "[link removed]"),
            ("/private", "[link removed]"),
            ("?query=private", PublicIncidentText.MissingImpactMessage),
            ("#private", PublicIncidentText.MissingImpactMessage),
            ("@service", PublicIncidentText.MissingImpactMessage),
            ("\\private", PublicIncidentText.MissingImpactMessage),
            ("%3A5432%2Fprivate", PublicIncidentText.MissingImpactMessage)
        ];

        foreach (var hostTemplate in hosts)
        {
            foreach (var dot in dotSeparators)
            {
                var host = hostTemplate.Replace(".", dot, StringComparison.Ordinal);
                foreach (var (continuation, expected) in continuations)
                    cases.Add(host + dot + continuation, expected);
                var emailExpected = hostTemplate == "db.internal" && dot == "."
                    ? "[redacted]."
                    : PublicIncidentText.MissingImpactMessage;
                cases.Add($"user@{host}{dot}", emailExpected);
            }
        }

        foreach (var dot in dotSeparators)
        {
            cases.Add($"localhost{dot}:5432/private", "[link removed]");
            cases.Add($"localhost{dot}/private", "[link removed]");
        }

        string[] mixedSeparators = [".", "。", "．", "｡", "\u2024", "\uFE52"];
        foreach (var internalSeparator in mixedSeparators)
        {
            var authority = $"db.example{internalSeparator}test";
            var version = $"v1.2{internalSeparator}3";
            cases.Add(authority + ":5432/private", "[link removed]");
            cases.Add(authority + "/private", "[link removed]");
            foreach (var trailingSeparator in mixedSeparators)
            {
                cases.Add(authority + trailingSeparator, "[link removed]");
                cases.Add(authority + trailingSeparator + ":5432/private", "[link removed]");
                cases.Add(authority + trailingSeparator + "/private", "[link removed]");
                if (internalSeparator != "." || trailingSeparator != ".")
                {
                    cases.Add(version + trailingSeparator + ":5432/private", "[link removed]");
                    cases.Add(version + trailingSeparator + "/private", "[link removed]");
                }
            }
        }

        cases.Add("db.1..:5432/private", PublicIncidentText.MissingImpactMessage);
        cases.Add("db.1.:not-a-port", PublicIncidentText.MissingImpactMessage);
        cases.Add("db.1.:", PublicIncidentText.MissingImpactMessage);
        cases.Add("db.1.%ZZ/private", PublicIncidentText.MissingImpactMessage);
        return cases;
    }

    private static TheoryData<string, string> CreateNumericFinalLabelBareAuthorityCases()
    {
        var cases = new TheoryData<string, string>
        {
            { "1db.1", "[link removed]" },
            { "Cover 1db.1", "Cover [link removed]" },
            { "1db.1?q=secret", PublicIncidentText.MissingImpactMessage },
            { "1db.1#fragment", PublicIncidentText.MissingImpactMessage },
            { "1db.1:5432/app", "[link removed]" },
            { "1db.1/path", "[link removed]" },
            { "Contact 1db.1.", "Contact [link removed]." },
            { "Contact 1db.1, please retry.", "Contact [link removed], please retry." },
            { "Database 1db.1。", "Database [link removed]。" }
        };

        foreach (var dot in new[] { ".", "。", "．", "｡", "\u2024", "\uFE52" })
        {
            cases.Add($"db{dot}1:5432/app", "[link removed]");
            cases.Add($"db{dot}1/path", "[link removed]");
            cases.Add($"db{dot}1?q=secret", PublicIncidentText.MissingImpactMessage);
            cases.Add($"db{dot}1#fragment", PublicIncidentText.MissingImpactMessage);
            cases.Add($"db{dot}1@service", PublicIncidentText.MissingImpactMessage);
            cases.Add($"user@db{dot}1", PublicIncidentText.MissingImpactMessage);
            cases.Add($"db{dot}1\\private", PublicIncidentText.MissingImpactMessage);
            cases.Add($"db{dot}1:", PublicIncidentText.MissingImpactMessage);
            cases.Add($"Contact db{dot}1:5432/app, please retry.", "Contact [link removed], please retry.");
            cases.Add($"Database db{dot}1/path{dot}", $"Database [link removed]{dot}");
            cases.Add($"db{dot}1%3A5432%2Fapp", PublicIncidentText.MissingImpactMessage);
        }

        cases.Add("db%2E1:5432/app", PublicIncidentText.MissingImpactMessage);
        cases.Add("db%2E1%3A5432%2Fapp", PublicIncidentText.MissingImpactMessage);
        cases.Add("db%252E1%253A5432%252Fapp", PublicIncidentText.MissingImpactMessage);
        return cases;
    }

    private static TheoryData<string> CreateNumericFinalLabelProseCases()
    {
        var cases = new TheoryData<string>
        {
            "Version 1.2 is available.",
            "Version 1.23 is available.",
            "v1.2.3",
            "Version v1.2.3 is available.",
            "Version db.1.2 is available.",
            "Version db.1.2.",
            "db.1",
            "Cover db.1",
            "e.g. Cover db.1",
            "Contact db.1.",
            "Contact db.1, please retry.",
            "Database db.1。"
        };

        foreach (var dot in new[] { "。", "．", "｡", "\u2024", "\uFE52" })
        {
            cases.Add($"db{dot}1");
            cases.Add($"Cover db{dot}1");
            cases.Add($"Contact db{dot}1.");
            cases.Add($"Contact db{dot}1, please retry.");
            cases.Add($"Database db{dot}1{dot}");
            cases.Add($"Version db{dot}1{dot}2 is available.");
            cases.Add($"v1{dot}2{dot}3");
        }

        foreach (var dot in new[] { ".", "。", "．", "｡", "\u2024", "\uFE52" })
        {
            cases.Add($"db{dot}1{dot}");
            cases.Add($"db{dot}1{dot}2{dot}");
            cases.Add($"v1{dot}2{dot}3{dot}");
        }

        string[] mixedSeparators = [".", "。", "．", "｡", "\u2024", "\uFE52"];
        foreach (var internalSeparator in mixedSeparators)
        {
            foreach (var trailingSeparator in mixedSeparators)
            {
                if (internalSeparator != "." || trailingSeparator != ".")
                    cases.Add($"v1.2{internalSeparator}3{trailingSeparator}");
            }
        }

        return cases;
    }

    private static TheoryData<string, string> CreateOneDotLeaderAndSmallFullStopCases()
    {
        var cases = new TheoryData<string, string>();
        foreach (var dot in new[] { "\u2024", "\uFE52" })
        {
            cases.Add($"db{dot}internal", "[link removed]");
            cases.Add($"db{dot}internal?q=secret", PublicIncidentText.MissingImpactMessage);
            cases.Add($"db{dot}internal#fragment", PublicIncidentText.MissingImpactMessage);
            cases.Add($"db{dot}internal/path", "[link removed]");
            cases.Add($"db{dot}internal:5432/path", "[link removed]");
            cases.Add($"Database db.internal{dot}", $"Database [link removed]{dot}");
            cases.Add($"Database db{dot}internal{dot}", $"Database [link removed]{dot}");
            cases.Add($"Contact db{dot}internal, please retry.", "Contact [link removed], please retry.");
            cases.Add($"Contact db{dot}internal;", "Contact [link removed];");
            cases.Add($"Contact db{dot}internal!", "Contact [link removed]!");
            cases.Add($"bücher{dot}example", "[link removed]");
            cases.Add($"例子{dot}测试", "[link removed]");
            cases.Add($"bücher{dot}example/path", "[link removed]");
            cases.Add($"例子{dot}测试:5432/path", "[link removed]");
            cases.Add($"1db{dot}internal", "[link removed]");
            cases.Add($"1db{dot}internal?q=secret", PublicIncidentText.MissingImpactMessage);
            cases.Add($"1db{dot}internal#fragment", PublicIncidentText.MissingImpactMessage);
            cases.Add($"1db{dot}internal:5432/app", "[link removed]");
            cases.Add($"db{dot}internal1", "[link removed]");
            cases.Add($"1db{dot}1", "[link removed]");
            cases.Add($"db{dot}internal1#fragment", PublicIncidentText.MissingImpactMessage);
            cases.Add($"db{dot}internal1:5432/app", "[link removed]");
            cases.Add($"Contact 1db{dot}internal.", "Contact [link removed].");
        }

        return cases;
    }

    public static TheoryData<string> ContextFreeClockCases { get; } = new()
    {
        "12:30",
        "12:30:45",
        "12:30:45.1234567",
        "01:02:03.1",
        "12:30Z",
        "12:30+00:00",
        "12:30:45+00:00",
        "12:30:45.1234567Z",
        "2026-11-29T12:30:45Z",
        "2026-11-29T12:30:45.1234567+00:00",
        "The rotation completed at 12:30:45.1234567 UTC."
    };

    public static TheoryData<string> MalformedPercentAuthorityCases { get; } = new()
    {
        "127.0.0.1%/private",
        "127.0.0.1%25/private",
        "127.0.0.1%!/private",
        "127.0.0.1%",
        "127.0.0.1%25",
        "127.0.0.1%!",
        "127.0.0.1%?private",
        "127.0.0.1%25?private",
        "127.0.0.1%!#private",
        "127.0.0.1%:8080/private",
        "db.internal%ZZ/private",
        "localhost%25eth0/private",
        "2130706433%ZZ/private",
        "0x7f000001%25eth0/private",
        "127%ZZ/private",
        "0177%25eth0/private",
        "https://db.internal%ZZ/private",
        "//db.internal%ZZ/private",
        "https://localhost%25eth0/private",
        "//2130706433%ZZ/private"
    };

    public static TheoryData<string, string[]> UnicodeCommentSplitCredentialCases { get; } = new()
    {
        { "to／＊comment＊／ken：SECRET", ["SECRET"] },
        { "to／／comment\nken：SECRET", ["SECRET"] },
        { "to＃comment\nken：SECRET", ["SECRET"] },
        { "to/＊comment＊/ken：SECRET", ["SECRET"] },
        { "to／*comment*/ken：SECRET", ["SECRET"] },
        { "tｏ%ZZken：SECRET", ["SECRET"] },
        { "tо%ZZken：SECRET", ["SECRET"] },
        { "to%ZZ／＊comment＊／ken：SECRET", ["SECRET"] },
        { "to%ZZ／／comment\nken：SECRET", ["SECRET"] },
        { "to%ZZ＃comment\nken：SECRET", ["SECRET"] },
        { PercentEncodeEveryByte("to／＊comment＊／ken：SECRET"), ["SECRET"] }
    };

    public static TheoryData<string, string[]> CentralizedSensitiveKeyCases { get; } =
        CreateCentralizedSensitiveKeyCases();

    public static TheoryData<string, string[]> CommentInternalSeparatorAssignmentCases { get; } =
        CreateCommentInternalSeparatorAssignmentCases();

    public static TheoryData<string, string[]> MalformedQuotedControlKeyCommentSeparatorCases { get; } =
        CreateMalformedQuotedControlKeyCommentSeparatorCases();

    private static TheoryData<string, string[]> CreateAfterCommentSeparatorAssignmentCases()
    {
        var cases = new TheoryData<string, string[]>();
        string[] keys = ["token", "apiKey", "password", "refreshToken"];
        string[] separators = [":", "=", "：", "＝"];
        string[] lineTerminators = ["\r", "\n", "\r\n", "\u0085", "\u2028", "\u2029"];
        string[] secretFragments = ["QZ73QX", "multi", "word", "tail"];
        const string secretValue = "QZ73QX multi word tail";

        foreach (var key in keys)
        {
            var (prefix, suffix) = SplitSensitiveKey(key);
            foreach (var separator in separators)
            {
                cases.Add($"{prefix}/*comment*/{separator} ignored {suffix}: {secretValue}", secretFragments);
                foreach (var terminator in lineTerminators)
                {
                    cases.Add($"{prefix}//comment{terminator}{separator} ignored {suffix}: {secretValue}",
                        secretFragments);
                }
            }
        }

        return cases;
    }

    private static TheoryData<string, string[]> CreateUnquotedMultiwordSensitiveAssignmentCases()
    {
        var cases = new TheoryData<string, string[]>();
        string[] keys = ["token", "apiKey", "password", "refreshToken"];
        string[] secretFragments = ["QZ73QX", "multi", "word", "tail"];
        const string secretValue = "QZ73QX multi word tail";

        foreach (var key in keys)
        {
            cases.Add($"{key}: {secretValue}", secretFragments);
            cases.Add($"{key}: {secretValue}; safe suffix", secretFragments);
            cases.Add($"{{\"{key}\": {secretValue}}}", secretFragments);
            cases.Add($"{{\"{key}\": {secretValue}}} safe suffix", secretFragments);
        }

        return cases;
    }

    private static TheoryData<string, string[]> CreateQuotedFirstMultiwordCredentialCases()
    {
        var cases = new TheoryData<string, string[]>();
        string[] keys = ["token", "apiKey", "password", "refreshToken"];
        string[] secretFragments = ["QZ73QX", "multi", "word", "tail"];

        foreach (var key in keys)
        {
            cases.Add($"{key}: \"QZ73QX\" multi word tail", secretFragments);
            cases.Add($"{key}: 'QZ73QX' multi word tail", secretFragments);
            cases.Add($"{key}: \"QZ73QX\"multi word tail", secretFragments);
            cases.Add($"{{\"{key}\":\"QZ73QX\" multi word tail}}", secretFragments);
        }

        cases.Add("Bearer \"QZ73QX\" multi word tail", secretFragments);
        cases.Add("Bearer 'QZ73QX' multi word tail", secretFragments);
        cases.Add("Bearer \"QZ73QX\"multi word tail", secretFragments);
        cases.Add("""Bearer \"QZ73QX\" multi word tail""", secretFragments);
        return cases;
    }

    private static TheoryData<string, string[]> CreateSpacedSensitiveKeyCases()
    {
        var cases = new TheoryData<string, string[]>();
        string[] keys =
        [
            "to ken", "api key", "pass word", "refresh token", "access key id", "api key id",
            "consumer key id", "signing key id", "encryption key id", "client key id", "private key id"
        ];
        string[] whitespace = [" ", "   ", "\t", "\n"];
        string[] commentGaps =
        [
            "/*comment*/",
            " /*comment*/ ",
            "//comment\n",
            " //comment\r\n",
            "#comment\n",
            " # comment\n"
        ];
        string[] unterminatedComments = ["/*comment: ", " //comment: ", " #comment: "];
        string[] secretFragments = ["QZ73QX", "multi", "word", "tail"];

        foreach (var key in keys)
        {
            foreach (var gap in whitespace)
            {
                var spacedKey = key.Replace(" ", gap, StringComparison.Ordinal);
                cases.Add($"{spacedKey}: QZ73QX multi word tail", secretFragments);
                cases.Add($"{{\"{spacedKey}\":\"QZ73QX\" multi word tail}}", secretFragments);
            }

            foreach (var commentGap in commentGaps)
            {
                cases.Add($"{key}{commentGap}: QZ73QX multi word tail", secretFragments);
                cases.Add($"{key}{commentGap}: \"QZ73QX\" multi word tail", secretFragments);
            }

            foreach (var comment in unterminatedComments)
                cases.Add($"{key}{comment}QZ73QX multi word tail", secretFragments);
        }

        cases.Add("api_key: QZ73QX multi word tail", secretFragments);
        cases.Add("\"api key\": QZ73QX multi word tail", secretFragments);
        return cases;
    }

    private static TheoryData<string, string[]> CreateCommentInternalSeparatorAssignmentCases()
    {
        var cases = new TheoryData<string, string[]>();
        string[] keys = ["api key", "pass word", "to ken", "refresh token"];
        string[] separators = [":", "=", "：", "＝"];
        string[] secretFragments = ["ZQ73XQ", "MULTIWORD71", "TAILWORD92"];
        const string marker = "ZQ73XQ";
        const string secretTail = "MULTIWORD71 TAILWORD92";

        foreach (var key in keys)
        {
            foreach (var separator in separators)
            {
                cases.Add($"{key}/*comment{separator} */{marker} {secretTail}", secretFragments);
                cases.Add($"{key}//comment{separator}\n{marker} {secretTail}", secretFragments);
                cases.Add($"{key}#comment{separator}\n{marker} {secretTail}", secretFragments);
                cases.Add($"{key}/*comment{separator} */\"{marker}\" {secretTail}", secretFragments);
                cases.Add($"{key}//comment{separator}\n'{marker}' {secretTail}", secretFragments);
                cases.Add($"{key}#comment{separator}\n\"{marker}\" {secretTail}", secretFragments);
                cases.Add($"\"{key}\" /*comment{separator} */\"{marker}\" {secretTail}", secretFragments);
                cases.Add($"'{key}'/*comment{separator} */{marker} {secretTail}", secretFragments);
                cases.Add($"{key}/*outer /* junk{separator} */ tail */{marker} {secretTail}", secretFragments);
                cases.Add($"{key}#junk /* {separator} */\n{marker} {secretTail}", secretFragments);
                cases.Add($"{key}/*junk*/ /*nested {separator} */{marker} {secretTail}", secretFragments);
            }
        }

        return cases;
    }

    private static TheoryData<string, string[]> CreateMalformedQuotedControlKeyCommentSeparatorCases()
    {
        var cases = new TheoryData<string, string[]>();
        string[] keys = ["api key", "pass word", "to ken", "refresh token"];
        string[] controls = ["\t", "\n", "\r"];
        string[] separators = [":", "=", "：", "＝"];
        string[] secretFragments = ["ZQ73XQ", "MULTIWORD71", "TAILWORD92"];
        const string marker = "ZQ73XQ";
        const string secretTail = "MULTIWORD71 TAILWORD92";

        foreach (var key in keys)
        {
            foreach (var control in controls)
            {
                var quotedKey = $"\"{key.Replace(" ", control, StringComparison.Ordinal)}\"";
                foreach (var separator in separators)
                {
                    cases.Add($"{quotedKey}/*comment{separator} */{marker} {secretTail}", secretFragments);
                    cases.Add($"{quotedKey}/*comment{separator} */\"{marker}\" {secretTail}", secretFragments);
                    cases.Add($"{quotedKey}//comment{separator}\n{marker} {secretTail}", secretFragments);
                    cases.Add($"{quotedKey}//comment{separator}\n'{marker}' {secretTail}", secretFragments);
                    cases.Add($"{quotedKey}#comment{separator}\n{marker} {secretTail}", secretFragments);
                    cases.Add($"{quotedKey}#comment{separator}\n\"{marker}\" {secretTail}", secretFragments);
                }
            }
        }

        return cases;
    }

    private static TheoryData<string, string[]> CreateFailClosedCommentAssignmentCases()
    {
        var cases = new TheoryData<string, string[]>();
        string[] keys = ["token", "apiKey", "password", "refreshToken"];
        string[] lineTerminators = ["\u0085", "\u2028", "\u2029"];
        string[] commentMarkers = ["#", "/*", "//"];
        string[] secretFragments = ["QZ73QX", "multi", "word", "tail"];
        const string secretValue = "QZ73QX multi word tail";

        foreach (var key in keys)
        {
            var (prefix, suffix) = SplitSensitiveKey(key);
            foreach (var terminator in lineTerminators)
            {
                cases.Add(
                    $"{prefix}//first{terminator}second {terminator}- {terminator}{suffix}: {secretValue}",
                    secretFragments);
            }

            foreach (var marker in commentMarkers)
            {
                cases.Add($"{prefix}{marker}arbitrary: {secretValue} {suffix}", secretFragments);
                cases.Add($"{prefix}{marker}arbitrary {secretValue} {suffix}", secretFragments);
            }
        }

        return cases;
    }

    private static TheoryData<string, string[]> CreateResidualCommentAssignmentCases()
    {
        var cases = new TheoryData<string, string[]>();
        string[] keys = ["token", "apiKey", "password", "refreshToken"];
        string[] separators = [":", "=", "：", "＝"];
        string[] secretFragments = ["QZ73QX", "multi", "word", "tail"];
        const string secretValue = "QZ73QX multi word tail";

        foreach (var key in keys)
        {
            var (prefix, suffix) = SplitSensitiveKey(key);
            foreach (var separator in separators)
            {
                cases.Add($"{prefix}#arbitrary{suffix}{separator} {secretValue}", secretFragments);
                cases.Add($"{prefix}/*arbitrary{suffix}{separator} {secretValue}", secretFragments);
                cases.Add($"{prefix}//arbitrary{suffix}{separator} {secretValue}", secretFragments);
                cases.Add($"{prefix}//arbitrary\u2028{suffix}{separator} {secretValue}", secretFragments);
                cases.Add($"{{\"{prefix}/*arbitrary*/{suffix}\"{separator} {secretValue}}}", secretFragments);
            }
        }

        return cases;
    }

    private static TheoryData<string, string[]> CreateCommentAndLeadingEscapeAssignmentCases()
    {
        var cases = new TheoryData<string, string[]>();
        string[] keys = ["token", "apiKey", "password", "refreshToken"];
        string[] templates =
        [
            "{0}/*comment*/: opaque {0} with spaces",
            "{0} /* comment */ ： opaque {0} with spaces",
            "{0} // comment : opaque {0} with spaces",
            "{0} # comment ＝ opaque {0} with spaces",
            "{0}/*comment*/\\qken: opaque {0} with spaces",
            "\\{0}: opaque {0} with spaces",
            "\\\\{0}: opaque {0} with spaces"
        ];
        string[] splitKeyTemplates =
        [
            "{0}/*comment*/{1}: opaque {2} with spaces",
            "{0} /* comment */ {1} = opaque {2} with spaces",
            "{0}//comment\n{1}： opaque {2} with spaces",
            "{0}//comment\r\n{1}＝opaque {2} with spaces",
            "{0}#comment {1}: opaque {2} with spaces",
            "{0}#comment\n{1}：opaque {2} with spaces",
            "{0}/*comment*/\\q{1}: opaque {2} with spaces",
            "{0}\\q/*comment*/{1}＝opaque {2} with spaces"
        ];

        foreach (var key in keys)
        {
            foreach (var template in templates)
            {
                var text = string.Format(template, key);
                cases.Add(text, [$"opaque {key} with spaces"]);
            }

            var split = SplitSensitiveKey(key);
            foreach (var template in splitKeyTemplates)
            {
                var text = string.Format(template, split.Item1, split.Item2, key);
                cases.Add(text, [$"opaque {key} with spaces"]);
            }
        }

        return cases;
    }

    [Theory]
    [MemberData(nameof(FailClosedCredentialCases))]
    public void Sanitize_returns_fixed_fallback_for_encoded_and_structured_credentials(string text,
        string[] forbiddenFragments)
    {
        var sanitized = PublicIncidentText.Sanitize(text);

        Assert.Equal(PublicIncidentText.MissingImpactMessage, sanitized);
        Assert.Equal(sanitized, PublicIncidentText.Sanitize(text));
        foreach (var fragment in forbiddenFragments)
            Assert.DoesNotContain(fragment, sanitized, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [MemberData(nameof(WhitespaceVariedPemMarkerCases))]
    public void Sanitize_and_RequiredPublicImpact_fail_closed_for_whitespace_varied_pem_markers(string text)
    {
        var encoded = PercentEncodeEveryByte(text);
        foreach (var candidate in new[] { text, encoded, PercentEncodeEveryByte(encoded) })
        {
            var sanitized = PublicIncidentText.Sanitize(candidate);

            Assert.Equal(PublicIncidentText.MissingImpactMessage, sanitized);
            Assert.Equal(PublicIncidentText.MissingImpactMessage, PublicIncidentText.RequiredPublicImpact(candidate));
            Assert.DoesNotContain("QZ73QX", sanitized, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("Capacity is 90%25; latency is 120ms.")]
    [InlineData("CPU%3A80%25")]
    [InlineData("Response completion is 50%25.")]
    public void Sanitize_preserves_safe_percent_encoded_operator_prose(string text)
    {
        Assert.Equal(text, PublicIncidentText.Sanitize(text));
    }

    [Theory]
    [MemberData(nameof(CanonicalizedDetectorCases))]
    public void Sanitize_fails_closed_after_each_percent_canonicalization_round(string text)
    {
        var sanitized = PublicIncidentText.Sanitize(text);

        Assert.Equal(PublicIncidentText.MissingImpactMessage, sanitized);
        Assert.Equal(sanitized, PublicIncidentText.Sanitize(text));
    }

    [Theory]
    [InlineData("%C0%AF")]
    [InlineData("%E0%80%AF")]
    [InlineData("%F0%80%80%AF")]
    [InlineData("%ED%A0%80")]
    [InlineData("%F4%90%80%80")]
    [InlineData("%C3")]
    [InlineData("%41%C3")]
    [InlineData("%41%C3%28")]
    [InlineData("%80")]
    [InlineData("%FE")]
    [InlineData("%00")]
    [InlineData("%25C0%25AF")]
    public void Sanitize_fails_closed_on_invalid_or_ambiguous_percent_encoded_utf8(string text)
    {
        Assert.Equal(PublicIncidentText.MissingImpactMessage, PublicIncidentText.Sanitize(text));
    }

    [Theory]
    [MemberData(nameof(MalformedPercentKeyCases))]
    public void Sanitize_fails_closed_for_malformed_percent_syntax_in_sensitive_keys(string text, string secret)
    {
        var sanitized = PublicIncidentText.Sanitize(text);

        Assert.Equal(PublicIncidentText.MissingImpactMessage, sanitized);
        Assert.DoesNotContain(secret, sanitized, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(55)]
    [InlineData(56)]
    [InlineData(57)]
    [InlineData(4096)]
    public void Sanitize_fails_closed_for_malformed_percent_key_junk_at_and_beyond_the_candidate_limit(int junkLength)
    {
        var text = "to%ZZ" + new string('/', junkLength) + "ken: SECRET";

        Assert.Equal(PublicIncidentText.MissingImpactMessage, PublicIncidentText.Sanitize(text));
    }

    [Theory]
    [InlineData("Capacity is 90% full: service remains available.")]
    [InlineData("The 100% success rate: customers are unaffected.")]
    public void Sanitize_preserves_safe_prose_with_malformed_percent_syntax(string text)
    {
        Assert.Equal(text, PublicIncidentText.Sanitize(text));
    }

    [Fact]
    public void Sanitize_fails_closed_when_percent_decoding_budget_is_exceeded()
    {
        var text = "token%3Adeep-encoded-secret";
        for (var round = 0; round < 8; round++)
            text = text.Replace("%", "%25", StringComparison.Ordinal);

        var sanitized = PublicIncidentText.Sanitize(text);

        Assert.Equal(PublicIncidentText.MissingImpactMessage, sanitized);
        Assert.DoesNotContain("deep-encoded-secret", sanitized, StringComparison.Ordinal);
    }

    public static TheoryData<string, string, string> MalformedSensitiveAssignmentCases { get; } = new()
    {
        { """to\qken: opaque-token-111""", "opaque-token-111", "[redacted]" },
        { """tok\xen = opaque-token-222""", "opaque-token-222", "[redacted]" },
        { """api\u12Key：opaque-api-333""", "opaque-api-333", "[redacted]" },
        { """pass\word＝opaque-password-444""", "opaque-password-444", "[redacted]" },
        { """refreshTo\qken = opaque-refresh-555""", "opaque-refresh-555", "[redacted]" },
        { """to\\qken: opaque-token-666""", "opaque-token-666", "[redacted]" },
        { """api\\xKey = opaque-api-777""", "opaque-api-777", "[redacted]" },
        { """pass\\word: opaque-password-888""", "opaque-password-888", "[redacted]" },
        { """refreshTo\\qken = opaque-refresh-999""", "opaque-refresh-999", "[redacted]" },
        { """{"to\qken":"opaque-token-111"}""", "opaque-token-111", "{[redacted]" },
        { """{"tok\xen":"opaque-token-222"}""", "opaque-token-222", "{[redacted]" },
        { """{"api\u12Key":"opaque-api-333"}""", "opaque-api-333", "{[redacted]" },
        { """{"pass\word":"opaque-password-444"}""", "opaque-password-444", "{[redacted]" },
        { """{"refreshTo\qken":"opaque-refresh-555"}""", "opaque-refresh-555", "{[redacted]" },
        { """{"to\\qken":"opaque-token-666"}""", "opaque-token-666", "{[redacted]" },
        { """{"api\\xKey":"opaque-api-777"}""", "opaque-api-777", "{[redacted]" },
        { """{"pass\\u12word":"opaque-password-888"}""", "opaque-password-888", "{[redacted]" },
        { """{"refreshTo\\qken":"opaque-refresh-999"}""", "opaque-refresh-999", "{[redacted]" },
        { """{'to\qken':'opaque-token-111'}""", "opaque-token-111", "{[redacted]" },
        { """{'api\\qKey':'opaque-api-222'}""", "opaque-api-222", "{[redacted]" },
        { """{"to\\qken" /* comment */ : "opaque-token-333"}""", "opaque-token-333", "{[redacted]" },
        { """{'api\qKey' // comment ： 'opaque-api-444'}""", "opaque-api-444", "{[redacted]" },
        { """{"pass\qword" # junk = opaque-password-555}""", "opaque-password-555", "{[redacted]" },
        { """{"refreshTo\qken" ： opaque-refresh-666}""", "opaque-refresh-666", "{[redacted]" },
        { """{"to\u005cqken":"opaque-token-777"}""", "opaque-token-777", "{[redacted]" },
        { """to\qken: opaque token with spaces""", "opaque token with spaces", "[redacted]" },
        { """{"api\qKey": opaque api with spaces}""", "opaque api with spaces", "{[redacted]" },
        { """{"pass\qword": {"nested":"opaque-password-888"}}""", "opaque-password-888", "{[redacted]" },
        { """{"refreshTo\qken": ["opaque-refresh-999"]}""", "opaque-refresh-999", "{[redacted]" },
        { """{"to\\qken": \"opaque-token-111\"}""", "opaque-token-111", "{[redacted]" },
        {
            """Incident to\qken: opaque credential with spaces; safe suffix""",
            "opaque credential with spaces", "Incident [redacted]"
        },
        { """{"to\qken:opaque-token-222"}""", "opaque-token-222", "{[redacted]" }
    };

    [Theory]
    [MemberData(nameof(MalformedSensitiveAssignmentCases))]
    public void Sanitize_redacts_malformed_sensitive_assignments_through_end_of_input(string text, string secret,
        string expected)
    {
        var sanitized = PublicIncidentText.Sanitize(text);

        Assert.DoesNotContain(secret, sanitized, StringComparison.Ordinal);
        Assert.DoesNotContain('\\', sanitized);
        Assert.Equal(expected, sanitized);
    }

    [Theory]
    [MemberData(nameof(CommentAndLeadingEscapeAssignmentCases))]
    public void Sanitize_redacts_comment_and_leading_escape_assignments_through_end_of_input(string text,
        string[] secrets)
    {
        var sanitized = PublicIncidentText.Sanitize(text);

        Assert.Equal("[redacted]", sanitized);
        foreach (var secret in secrets)
            Assert.DoesNotContain(secret, sanitized, StringComparison.Ordinal);
        Assert.DoesNotContain('\\', sanitized);
    }

    [Theory]
    [MemberData(nameof(ResidualCommentAssignmentCases))]
    public void Sanitize_redacts_residual_comment_split_assignments(string text, string[] secrets)
    {
        var sanitized = PublicIncidentText.Sanitize(text);

        Assert.NotEqual(text, sanitized);
        foreach (var secret in secrets)
            Assert.DoesNotContain(secret, sanitized, StringComparison.Ordinal);
        Assert.DoesNotContain('\\', sanitized);
    }

    [Theory]
    [MemberData(nameof(FailClosedCommentAssignmentCases))]
    public void Sanitize_fails_closed_for_residual_comment_bypasses(string text, string[] secrets)
    {
        var sanitized = PublicIncidentText.Sanitize(text);

        Assert.Equal("[redacted]", sanitized);
        foreach (var secret in secrets)
            Assert.DoesNotContain(secret, sanitized, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(AfterCommentSeparatorAssignmentCases))]
    public void Sanitize_redacts_comment_split_keys_across_intermediate_separators(string text, string[] secrets)
    {
        var sanitized = PublicIncidentText.Sanitize(text);

        Assert.Equal("[redacted]", sanitized);
        foreach (var secret in secrets)
            Assert.DoesNotContain(secret, sanitized, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(UnquotedMultiwordSensitiveAssignmentCases))]
    public void Sanitize_redacts_unquoted_multiword_values_through_end_of_input(string text, string[] secrets)
    {
        var sanitized = PublicIncidentText.Sanitize(text);

        Assert.Equal(text.StartsWith('{') ? "{[redacted]" : "[redacted]", sanitized);
        foreach (var secret in secrets)
            Assert.DoesNotContain(secret, sanitized, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(QuotedFirstMultiwordCredentialCases))]
    public void Sanitize_redacts_quoted_first_multiword_credentials_through_end_of_input(string text,
        string[] secrets)
    {
        var sanitized = PublicIncidentText.Sanitize(text);

        Assert.Equal(text.StartsWith('{') ? "{[redacted]" : "[redacted]", sanitized);
        foreach (var secret in secrets)
            Assert.DoesNotContain(secret, sanitized, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(SpacedSensitiveKeyCases))]
    public void Sanitize_redacts_bounded_whitespace_split_sensitive_keys(string text, string[] secrets)
    {
        var sanitized = PublicIncidentText.Sanitize(text);

        Assert.Equal(text.StartsWith('{') ? "{[redacted]" : "[redacted]", sanitized);
        foreach (var secret in secrets)
            Assert.DoesNotContain(secret, sanitized, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(CommentInternalSeparatorAssignmentCases))]
    public void Sanitize_fails_closed_for_comment_internal_assignment_separators(string text,
        string[] secretFragments)
    {
        var sanitized = PublicIncidentText.Sanitize(text);

        Assert.Equal("[redacted]", sanitized);
        foreach (var secret in secretFragments)
            Assert.DoesNotContain(secret, sanitized, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(MalformedQuotedControlKeyCommentSeparatorCases))]
    public void Sanitize_fails_closed_for_malformed_quoted_control_key_comment_separators(string text,
        string[] secretFragments)
    {
        var sanitized = PublicIncidentText.Sanitize(text);

        Assert.Equal("[redacted]", sanitized);
        foreach (var secret in secretFragments)
            Assert.DoesNotContain(secret, sanitized, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("token: \"QZ73QX\", safe suffix", "[redacted], safe suffix")]
    [InlineData("token: 'QZ73QX' ; safe suffix", "[redacted] ; safe suffix")]
    [InlineData("Bearer \"QZ73QX\"; safe suffix", "[redacted]; safe suffix")]
    [InlineData("token: {\"x\":\"QZ73QX\"}, safe suffix", "[redacted], safe suffix")]
    [InlineData("token: [\"QZ73QX\"]; safe suffix", "[redacted]; safe suffix")]
    [InlineData("{\"token\":\"QZ73QX\"} safe suffix", "{[redacted]} safe suffix")]
    public void Sanitize_preserves_text_after_unambiguous_quoted_value_delimiters(string text, string expected)
    {
        Assert.Equal(expected, PublicIncidentText.Sanitize(text));
    }

    [Theory]
    [InlineData("Incident api key rotation failed: Customers may be affected.")]
    [InlineData("The api key details: Customers may be affected.")]
    [InlineData("api key extra/*comment*/: QZ73QX multi word tail")]
    [InlineData("api key extra /*comment*/\n: QZ73QX multi word tail")]
    [InlineData("api key extra #comment\n: QZ73QX multi word tail")]
    public void Sanitize_does_not_expand_spaced_key_matching_into_unbounded_prose(string text)
    {
        Assert.Equal(text, PublicIncidentText.Sanitize(text));
    }

    [Theory]
    [InlineData(58, true)]
    [InlineData(59, false)]
    public void Sanitize_preserves_bounded_spaced_key_character_limit(int prefixLength, bool redacts)
    {
        var text = new string('a', prefixLength) + "api key/*comment*/: QZ73QX multi word tail";

        Assert.Equal(redacts ? "[redacted]" : text, PublicIncidentText.Sanitize(text));
    }

    [Fact]
    public void Sanitize_fails_closed_when_comment_separator_reconstruction_budget_is_exceeded()
    {
        var text = "to/*comment*/" + string.Concat(Enumerable.Repeat(":x ", 257))
            + "ken: QZ73QX multi word tail";

        Assert.Equal("[redacted]", PublicIncidentText.Sanitize(text));
    }

    [Theory]
    [InlineData("Incident /* comment */ details: Customers may be affected.", "Incident /* comment */ details: Customers may be affected.")]
    [InlineData("foo/*comment*/: ignored bar: Customers may be affected.", "foo/*comment*/: ignored bar: Customers may be affected.")]
    [InlineData("Incident # comment details: Customers may be affected.", "Incident # comment details: Customers may be affected.")]
    [InlineData("api#comment junk Key: opaque api with spaces", "[redacted]")]
    [InlineData("api#comment: ignored Key: opaque api with spaces", "[redacted]")]
    [InlineData("api#commentKey: opaque api with spaces", "[redacted]")]
    [InlineData("api# comment Key: opaque api with spaces", "[redacted]")]
    [InlineData("Incident to/*comment*/ken: opaque token with spaces", "Incident [redacted]")]
    [InlineData("to/*comment: ignored*/ken: opaque token with spaces", "[redacted]")]
    [InlineData("to/*xken: QZ73QX multi word tail*/", "[redacted]")]
    [InlineData("to//comment: ignored\nken: opaque token with spaces", "[redacted]")]
    [InlineData("to//xken: QZ73QX multi word tail\nsafe suffix", "[redacted]")]
    [InlineData("""{"to/*comment*/ken":"opaque token with spaces"}""", "{[redacted]}")]
    public void Sanitize_reconstructs_only_sensitive_split_keys(string text, string expected)
    {
        Assert.Equal(expected, PublicIncidentText.Sanitize(text));
    }

    [Theory]
    [InlineData("eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiJqd3QtY3JlZGVudGlhbCJ9.c2lnbmF0dXJlLWNyZWRlbnRpYWw=", "[redacted]")]
    [InlineData("Credential: Bearer \\\"opaque bearer credential\\\"", "Credential: [redacted]")]
    [InlineData("""{"tokenValue":"opaque-camel-token","refreshToken":"opaque-camel-refresh"}""", "{[redacted],[redacted]}")]
    [InlineData("token﹕opaque-small-colon-token", "[redacted]")]
    [InlineData("apiKey﹦opaque-small-equals-token", "[redacted]")]
    public void Sanitize_preserves_existing_credential_protections(string text, string expected)
    {
        Assert.Equal(expected, PublicIncidentText.Sanitize(text));
    }

    [Theory]
    [MemberData(nameof(PublicUrlRedactionCases))]
    public void Sanitize_redacts_bare_authorities_and_opaque_absolute_uris(string text, string[] secrets)
    {
        var sanitized = PublicIncidentText.Sanitize(text);

        Assert.Equal("[link removed]", sanitized);
        foreach (var secret in secrets)
            Assert.DoesNotContain(secret, sanitized, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(PublicUrlBoundaryCases))]
    public void Sanitize_detects_urls_after_punctuation_and_query_prefixes(string text, string[] expectedFragments)
    {
        var sanitized = PublicIncidentText.Sanitize(text);

        Assert.DoesNotContain("service", sanitized, StringComparison.Ordinal);
        Assert.DoesNotContain("127.0.0.1", sanitized, StringComparison.Ordinal);
        foreach (var fragment in expectedFragments)
            Assert.Contains(fragment, sanitized, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(BearerAssignmentCases))]
    public void Sanitize_does_not_let_bearer_consume_sensitive_assignment_syntax(string text, string expected)
    {
        var sanitized = PublicIncidentText.Sanitize(text);

        Assert.Equal(expected, sanitized);
        Assert.DoesNotContain("SECRET", sanitized, StringComparison.Ordinal);
        Assert.DoesNotContain("opaque-secret", sanitized, StringComparison.Ordinal);
        Assert.Equal(sanitized, PublicIncidentText.Sanitize(text));
    }

    [Fact]
    public void Sanitize_fails_closed_when_bearer_assignment_candidate_exceeds_prefix_bound()
    {
        var text = "Bearer /*" + new string('x', 300) + "*/ token: SECRET";

        Assert.Equal("[redacted]", PublicIncidentText.Sanitize(text));
    }

    [Theory]
    [MemberData(nameof(BearerStructuredCredentialCases))]
    public void Sanitize_redacts_complete_bearer_structured_credentials(string text, string[] secrets)
    {
        var sanitized = PublicIncidentText.Sanitize(text);

        Assert.Equal("[redacted]", sanitized);
        Assert.Equal(sanitized, PublicIncidentText.Sanitize(text));
        foreach (var secret in secrets)
            Assert.DoesNotContain(secret, sanitized, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(EscapedQuoteCredentialCases))]
    public void Sanitize_redacts_escaped_quote_credentials_through_end_of_input(string text, string[] secrets)
    {
        Assert.Equal("[redacted]", PublicIncidentText.Sanitize(text));
        Assert.Equal("[redacted]", PublicIncidentText.RequiredPublicImpact(text));
        foreach (var secret in secrets)
            Assert.DoesNotContain(secret, PublicIncidentText.Sanitize(text), StringComparison.Ordinal);

        var encoded = PercentEncodeEveryByte(text);
        Assert.Equal(PublicIncidentText.MissingImpactMessage, PublicIncidentText.Sanitize(encoded));
        Assert.Equal(PublicIncidentText.MissingImpactMessage,
            PublicIncidentText.Sanitize(PercentEncodeEveryByte(encoded)));
    }

    [Theory]
    [MemberData(nameof(SensitiveBalancedValueCases))]
    public void Sanitize_ignores_comment_delimiters_and_escaped_quotes_in_balanced_values(string text,
        string[] secrets)
    {
        Assert.Equal("[redacted]", PublicIncidentText.Sanitize(text));
        Assert.Equal("[redacted]", PublicIncidentText.RequiredPublicImpact(text));
        foreach (var secret in secrets)
            Assert.DoesNotContain(secret, PublicIncidentText.Sanitize(text), StringComparison.Ordinal);

        var encoded = PercentEncodeEveryByte(text);
        Assert.Equal(PublicIncidentText.MissingImpactMessage, PublicIncidentText.Sanitize(encoded));
        Assert.Equal(PublicIncidentText.MissingImpactMessage,
            PublicIncidentText.Sanitize(PercentEncodeEveryByte(encoded)));
    }

    [Theory]
    [MemberData(nameof(UnterminatedSensitiveCommentCases))]
    public void Sanitize_fails_closed_for_unterminated_comments_after_sensitive_keys(string text, string[] secrets)
    {
        Assert.Equal("[redacted]", PublicIncidentText.Sanitize(text));
        Assert.Equal("[redacted]", PublicIncidentText.RequiredPublicImpact(text));
        foreach (var secret in secrets)
            Assert.DoesNotContain(secret, PublicIncidentText.Sanitize(text), StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(MalformedPercentKeyShapeCases))]
    public void Sanitize_fails_closed_for_bounded_malformed_percent_key_shapes(string text)
    {
        Assert.Equal(PublicIncidentText.MissingImpactMessage, PublicIncidentText.Sanitize(text));
        var encoded = PercentEncodeEveryByte(text);
        Assert.Equal(PublicIncidentText.MissingImpactMessage, PublicIncidentText.Sanitize(encoded));
        Assert.Equal(PublicIncidentText.MissingImpactMessage,
            PublicIncidentText.Sanitize(PercentEncodeEveryByte(encoded)));
    }

    [Theory]
    [MemberData(nameof(NativeScriptCredentialCases))]
    public void Sanitize_fails_closed_for_native_script_credential_assignments(string text, string[] secrets)
    {
        foreach (var candidate in new[] { text, PercentEncodeEveryByte(text), PercentEncodeEveryByte(PercentEncodeEveryByte(text)) })
        {
            var sanitized = PublicIncidentText.Sanitize(candidate);
            Assert.Equal(PublicIncidentText.MissingImpactMessage, sanitized);
            foreach (var secret in secrets)
                Assert.DoesNotContain(secret, sanitized, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Theory]
    [MemberData(nameof(SafeRussianProseCases))]
    public void Sanitize_preserves_reviewed_safe_russian_prose(string text)
    {
        Assert.Equal(text, PublicIncidentText.Sanitize(text));
        var encoded = PercentEncodeEveryByte(text);
        Assert.Equal(encoded, PublicIncidentText.Sanitize(encoded));
    }

    [Theory]
    [MemberData(nameof(CompleteBareAuthorityCases))]
    public void Sanitize_redacts_complete_bare_dns_and_localhost_authorities(string text, string expected)
    {
        Assert.Equal(expected, PublicIncidentText.Sanitize(text));

        var encoded = PercentEncodeEveryByte(text);
        Assert.Equal(PublicIncidentText.MissingImpactMessage, PublicIncidentText.Sanitize(encoded));
        Assert.Equal(PublicIncidentText.MissingImpactMessage,
            PublicIncidentText.Sanitize(PercentEncodeEveryByte(encoded)));
    }

    [Theory]
    [MemberData(nameof(IdnaDotSeparatorBareAuthorityCases))]
    [MemberData(nameof(OneDotLeaderAndSmallFullStopCases))]
    public void Sanitize_and_RequiredPublicImpact_redact_idna_dot_separator_authorities(string text, string expected)
    {
        Assert.Equal(expected, PublicIncidentText.Sanitize(text));
        Assert.Equal(expected, PublicIncidentText.RequiredPublicImpact(text));

        var encoded = PercentEncodeEveryByte(text);
        foreach (var candidate in new[] { encoded, PercentEncodeEveryByte(encoded) })
        {
            Assert.Equal(PublicIncidentText.MissingImpactMessage, PublicIncidentText.Sanitize(candidate));
            Assert.Equal(PublicIncidentText.MissingImpactMessage, PublicIncidentText.RequiredPublicImpact(candidate));
        }
    }

    [Theory]
    [MemberData(nameof(NumericFinalLabelBareAuthorityCases))]
    public void Sanitize_and_RequiredPublicImpact_redact_numeric_final_label_authorities(string text, string expected)
    {
        Assert.Equal(expected, PublicIncidentText.Sanitize(text));
        Assert.Equal(expected, PublicIncidentText.RequiredPublicImpact(text));

        var encoded = PercentEncodeEveryByte(text);
        foreach (var candidate in new[] { encoded, PercentEncodeEveryByte(encoded) })
        {
            Assert.Equal(PublicIncidentText.MissingImpactMessage, PublicIncidentText.Sanitize(candidate));
            Assert.Equal(PublicIncidentText.MissingImpactMessage, PublicIncidentText.RequiredPublicImpact(candidate));
        }
    }

    [Theory]
    [MemberData(nameof(NumericFinalLabelProseCases))]
    public void Sanitize_and_RequiredPublicImpact_preserve_numeric_final_label_prose(string text)
    {
        Assert.Equal(text, PublicIncidentText.Sanitize(text));
        Assert.Equal(text, PublicIncidentText.RequiredPublicImpact(text));

        var encoded = PercentEncodeEveryByte(text);
        foreach (var candidate in new[] { encoded, PercentEncodeEveryByte(encoded) })
        {
            Assert.Equal(candidate, PublicIncidentText.Sanitize(candidate));
            Assert.Equal(candidate, PublicIncidentText.RequiredPublicImpact(candidate));
        }
    }

    [Theory]
    [MemberData(nameof(TrailingRootDotStructuredAuthorityCases))]
    public void Sanitize_and_RequiredPublicImpact_enforce_trailing_root_dot_structured_authorities(string text,
        string expected)
    {
        Assert.Equal(expected, PublicIncidentText.Sanitize(text));
        Assert.Equal(expected, PublicIncidentText.RequiredPublicImpact(text));

        var encoded = PercentEncodeEveryByte(text);
        foreach (var candidate in new[] { encoded, PercentEncodeEveryByte(encoded) })
        {
            Assert.Equal(PublicIncidentText.MissingImpactMessage, PublicIncidentText.Sanitize(candidate));
            Assert.Equal(PublicIncidentText.MissingImpactMessage, PublicIncidentText.RequiredPublicImpact(candidate));
        }
    }

    [Theory]
    [InlineData("user@example.test")]
    [InlineData("user+tag@example.test")]
    [InlineData("user@1db.internal")]
    public void Sanitize_preserves_ascii_email_negative_controls(string text)
    {
        Assert.Equal("[redacted]", PublicIncidentText.Sanitize(text));
        Assert.Equal("[redacted]", PublicIncidentText.RequiredPublicImpact(text));
    }

    [Theory]
    [InlineData("Use e.g. in ordinary prose.")]
    [InlineData("Version 1.2 is available.")]
    [InlineData("Version 1.23 is available.")]
    [InlineData("The localhostish service is healthy.")]
    public void Sanitize_preserves_non_authority_dotted_prose(string text)
    {
        Assert.Equal(text, PublicIncidentText.Sanitize(text));
    }

    [Theory]
    [MemberData(nameof(ContextFreeClockCases))]
    public void Sanitize_preserves_context_free_clock_forms(string text)
    {
        Assert.Equal(text, PublicIncidentText.Sanitize(text));
    }

    [Theory]
    [InlineData("12:30/private", "[link removed]")]
    [InlineData("12:30?private", PublicIncidentText.MissingImpactMessage)]
    [InlineData("12:30#private", PublicIncidentText.MissingImpactMessage)]
    [InlineData("12:30@private", PublicIncidentText.MissingImpactMessage)]
    [InlineData("12:30\\private", PublicIncidentText.MissingImpactMessage)]
    [InlineData("12:30%private", PublicIncidentText.MissingImpactMessage)]
    [InlineData("12:30=private", PublicIncidentText.MissingImpactMessage)]
    [InlineData("12:30&private", PublicIncidentText.MissingImpactMessage)]
    [InlineData("12:30|private", PublicIncidentText.MissingImpactMessage)]
    [InlineData("12:30:45?private", PublicIncidentText.MissingImpactMessage)]
    [InlineData("2026-11-29T12:30:45Z?private", PublicIncidentText.MissingImpactMessage)]
    [InlineData("12:30:45/private", PublicIncidentText.MissingImpactMessage)]
    [InlineData("12:30:45.12345678", PublicIncidentText.MissingImpactMessage)]
    [InlineData("99:99", "[link removed]")]
    public void Sanitize_does_not_treat_actual_or_invalid_authorities_as_clocks(string text, string expected)
    {
        Assert.Equal(expected, PublicIncidentText.Sanitize(text));
    }

    [Theory]
    [MemberData(nameof(MalformedPercentAuthorityCases))]
    public void Sanitize_fails_closed_for_malformed_percent_authority_and_path_candidates(string text)
    {
        Assert.Equal(PublicIncidentText.MissingImpactMessage, PublicIncidentText.Sanitize(text));
        var encoded = PercentEncodeEveryByte(text);
        Assert.Equal(PublicIncidentText.MissingImpactMessage, PublicIncidentText.Sanitize(encoded));
        Assert.Equal(PublicIncidentText.MissingImpactMessage,
            PublicIncidentText.Sanitize(PercentEncodeEveryByte(encoded)));
    }

    [Theory]
    [MemberData(nameof(AmbiguousUserinfoCases))]
    public void Sanitize_fails_closed_for_ambiguous_userinfo(string text)
    {
        var sanitized = PublicIncidentText.Sanitize(text);

        Assert.Equal(PublicIncidentText.MissingImpactMessage, sanitized);
        Assert.DoesNotContain(text, sanitized, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("user@example.test")]
    [InlineData("user+tag@example.test")]
    [InlineData("user@1db.internal")]
    public void Sanitize_still_redacts_complete_ascii_email_userinfo(string text)
    {
        Assert.Equal("[redacted]", PublicIncidentText.Sanitize(text));
    }

    [Theory]
    [MemberData(nameof(UnicodeCredentialCases))]
    public void Sanitize_fails_closed_for_unicode_credential_candidates(string text)
    {
        var sanitized = PublicIncidentText.Sanitize(text);

        Assert.Equal(PublicIncidentText.MissingImpactMessage, sanitized);
        Assert.DoesNotContain("opaque-", sanitized, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(sanitized, PublicIncidentText.Sanitize(text));
    }

    [Theory]
    [MemberData(nameof(PublicUrlLexicalSuffixCases))]
    public void Sanitize_fails_closed_for_lexically_separated_or_invalid_authorities(string text, string[] secrets)
    {
        var sanitized = PublicIncidentText.Sanitize(text);

        Assert.Equal(PublicIncidentText.MissingImpactMessage, sanitized);
        foreach (var secret in secrets)
            Assert.DoesNotContain(secret, sanitized, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [MemberData(nameof(NativeUnicodeAssignmentCases))]
    public void Sanitize_fails_closed_for_native_script_assignments_with_unicode_values(string text, string[] secrets)
    {
        var sanitized = PublicIncidentText.Sanitize(text);

        Assert.Equal(PublicIncidentText.MissingImpactMessage, sanitized);
        foreach (var secret in secrets)
            Assert.DoesNotContain(secret, sanitized, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [MemberData(nameof(UnicodeCommentSplitCredentialCases))]
    public void Sanitize_fails_closed_for_unicode_comment_split_and_malformed_percent_keys(string text, string[] secrets)
    {
        var sanitized = PublicIncidentText.Sanitize(text);

        Assert.Equal(PublicIncidentText.MissingImpactMessage, sanitized);
        foreach (var secret in secrets)
            Assert.DoesNotContain(secret, sanitized, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [MemberData(nameof(ConfusableEmailCases))]
    public void Sanitize_fails_closed_for_confusable_email_separators(string text)
    {
        Assert.Equal(PublicIncidentText.MissingImpactMessage, PublicIncidentText.Sanitize(text));
    }

    [Theory]
    [InlineData("ｔｏｋｅｎ：opaque-encoded-fullwidth-key")]
    [InlineData("Ｂｅａｒｅｒ opaque-encoded-fullwidth-bearer")]
    [InlineData("user＠example.test")]
    public void Sanitize_fails_closed_for_percent_encoded_unicode_credentials(string text)
    {
        Assert.Equal(PublicIncidentText.MissingImpactMessage,
            PublicIncidentText.Sanitize(PercentEncodeEveryByte(text)));
    }

    [Theory]
    [InlineData("Ｓｔａｔｕｓ： Ｏｐｅｒａｔｉｏｎａｌ")]
    [InlineData("＂Ｓｔａｔｕｓ＂： Ｏｐｅｒａｔｉｏｎａｌ")]
    [InlineData("服务运行正常：影响已解除。")]
    [InlineData("Café: latency is normal.")]
    [InlineData("Café: normal.")]
    [InlineData("Cafe\u0301: normal.")]
    [InlineData("naïve: latency is normal.")]
    [InlineData("naïve: normal.")]
    [InlineData("Café/*comment*/: normal.")]
    [InlineData("naïve: 服务运行正常。")]
    [InlineData("Status — operational: customers are affected.")]
    [InlineData("Status – operational: customers are affected.")]
    public void Sanitize_preserves_safe_unicode_prose_with_assignment_like_punctuation(string text)
    {
        Assert.Equal(text, PublicIncidentText.Sanitize(text));
        Assert.Equal(text, PublicIncidentText.RequiredPublicImpact(text));
    }

    [Theory]
    [MemberData(nameof(PublicEncodedUrlCases))]
    public void Sanitize_fails_closed_for_percent_encoded_bare_ips_and_uri_bypasses(string text, string[] secrets)
    {
        var sanitized = PublicIncidentText.Sanitize(text);

        Assert.Equal(PublicIncidentText.MissingImpactMessage, sanitized);
        foreach (var secret in secrets)
            Assert.DoesNotContain(secret, sanitized, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [MemberData(nameof(PublicAmbiguousUriCases))]
    public void Sanitize_fails_closed_for_ambiguous_scheme_payload_tokens(string text, string[] secrets)
    {
        var sanitized = PublicIncidentText.Sanitize(text);

        Assert.Equal(PublicIncidentText.MissingImpactMessage, sanitized);
        foreach (var secret in secrets)
            Assert.DoesNotContain(secret, sanitized, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("Status: operational")]
    [InlineData("Impact: customers may experience delays.")]
    [InlineData("CPU: 80% latency is elevated.")]
    [InlineData("The rotation completed at 12:30 UTC.")]
    public void Sanitize_preserves_ordinary_colon_prose(string text)
    {
        Assert.Equal(text, PublicIncidentText.Sanitize(text));
    }

    [Theory]
    [MemberData(nameof(CentralizedSensitiveKeyCases))]
    public void Sanitize_redacts_centralized_sensitive_key_vocabulary(string key, string[] secrets)
    {
        var sanitized = PublicIncidentText.Sanitize($"{key}: opaque-centralized-secret");

        Assert.Equal("[redacted]", sanitized);
        foreach (var secret in secrets)
            Assert.DoesNotContain(secret, sanitized, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("See https://example.test/path for details.", "See [link removed] for details.")]
    [InlineData("Database postgresql://user:pass@db.example.test:5432/app is unavailable.", "Database [link removed] is unavailable.")]
    [InlineData("ftp://example.test/private", "[link removed]")]
    [InlineData("mongodb+srv://user:pass@cluster.example.test/db", "[link removed]")]
    [InlineData("jdbc:postgresql://db.example.test/app", "[link removed]")]
    [InlineData("//example.test/private", "[link removed]")]
    [InlineData("//service/private", "[link removed]")]
    [InlineData("//user:pass@example.test/private", "[link removed]")]
    [InlineData("//localhost:8080/private", "[link removed]")]
    public void Sanitize_redacts_supported_url_schemes_and_protocol_relative_urls(string text, string expected)
    {
        Assert.Equal(expected, PublicIncidentText.Sanitize(text));
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r")]
    [InlineData("\r\n")]
    [InlineData("\u0085")]
    [InlineData("\u2028")]
    [InlineData("\u2029")]
    public void Sanitize_redacts_protocol_relative_single_label_authority_before_line_terminators(string terminator)
    {
        var text = $"//service{terminator}Trailing prose";

        Assert.Equal($"[link removed]{terminator}Trailing prose", PublicIncidentText.Sanitize(text));
    }

    [Theory]
    [InlineData("2130706433")]
    [InlineData("0x7f000001")]
    [InlineData("The aggregate count is 2130706433.")]
    [InlineData("The worker id is 0x7f000001.")]
    [InlineData("The rotation completed at 12:30 UTC.")]
    public void Sanitize_preserves_ordinary_numbers_without_url_context(string text)
    {
        Assert.Equal(text, PublicIncidentText.Sanitize(text));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("bad\u200Bimpact")]
    [InlineData("bad\nimpact")]
    public void RequiredPublicImpact_rejects_missing_control_or_invisible_values(string? text)
    {
        Assert.Throws<OpsRequestException>(() => PublicIncidentText.RequiredPublicImpact(text));
    }

    [Theory]
    [InlineData("Customers may experience delays.")]
    [InlineData("服务运行正常，影响已解除。")]
    [InlineData("Café latency is normal.")]
    public void RequiredPublicImpact_preserves_safe_prose(string text)
    {
        Assert.Equal(text, PublicIncidentText.RequiredPublicImpact($"  {text}  "));
    }

    [Theory]
    [MemberData(nameof(BearerAssignmentCases))]
    public void RequiredPublicImpact_uses_the_same_bearer_assignment_redaction(string text, string expected)
    {
        Assert.Equal(expected, PublicIncidentText.RequiredPublicImpact(text));
    }

    [Theory]
    [MemberData(nameof(BearerStructuredCredentialCases))]
    public void RequiredPublicImpact_redacts_complete_bearer_structured_credentials(string text, string[] secrets)
    {
        var sanitized = PublicIncidentText.RequiredPublicImpact(text);

        Assert.Equal("[redacted]", sanitized);
        foreach (var secret in secrets)
            Assert.DoesNotContain(secret, sanitized, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(AmbiguousUserinfoCases))]
    public void RequiredPublicImpact_fails_closed_for_ambiguous_userinfo(string text)
    {
        Assert.Equal(PublicIncidentText.MissingImpactMessage, PublicIncidentText.RequiredPublicImpact(text));
    }

    [Theory]
    [MemberData(nameof(UnicodeCredentialCases))]
    public void RequiredPublicImpact_fails_closed_for_unicode_credential_candidates(string text)
    {
        Assert.Equal(PublicIncidentText.MissingImpactMessage, PublicIncidentText.RequiredPublicImpact(text));
    }

    [Theory]
    [MemberData(nameof(ConfusableEmailCases))]
    public void RequiredPublicImpact_fails_closed_for_confusable_email_separators(string text)
    {
        Assert.Equal(PublicIncidentText.MissingImpactMessage, PublicIncidentText.RequiredPublicImpact(text));
    }

    [Fact]
    public void RequiredPublicImpact_enforces_the_public_impact_length_limit()
    {
        var maximum = new string('i', PublicIncidentText.MaximumLength);

        Assert.Equal(maximum, PublicIncidentText.RequiredPublicImpact(maximum));
        Assert.Throws<OpsRequestException>(() =>
            PublicIncidentText.RequiredPublicImpact(maximum + "i"));
    }

    [Theory]
    [InlineData("token: [redacted]super-secret")]
    [InlineData("password: [redacted] super-secret")]
    [InlineData("token: [redacted], super-secret")]
    public void Sanitize_does_not_trust_literal_redaction_markers_in_sensitive_assignments(string text)
    {
        Assert.Equal("[redacted]", PublicIncidentText.Sanitize(text));
    }

    [Theory]
    [InlineData("token: Bearer opaque-secret", "token: [redacted]")]
    [InlineData("password: Bearer opaque-secret", "password: [redacted]")]
    public void Sanitize_skips_only_complete_generated_redaction_markers(string text, string expected)
    {
        Assert.Equal(expected, PublicIncidentText.Sanitize(text));
    }

    [Theory]
    [InlineData("tokens: opaque-token-value")]
    [InlineData("secrets: opaque-secret-value")]
    [InlineData("passwords: opaque-password-value")]
    [InlineData("apiTokens: opaque-api-token-value")]
    [InlineData("idTokens: opaque-id-token-value")]
    [InlineData("accessTokens: opaque-access-token-value")]
    [InlineData("refreshTokens: opaque-refresh-token-value")]
    [InlineData("clientSecrets: opaque-client-secret-value")]
    [InlineData("apiKeys: opaque-api-key-value")]
    [InlineData("tenantIds: opaque-tenant-id-value")]
    [InlineData("passphrases: opaque-passphrase-value")]
    public void Sanitize_redacts_bounded_plural_and_stemmed_credential_keys(string text)
    {
        Assert.Equal("[redacted]", PublicIncidentText.Sanitize(text));
    }

    [Theory]
    [InlineData("tokenizer: safe operator prose")]
    [InlineData("secretary: safe operator prose")]
    [InlineData("monkey: safe operator prose")]
    public void Sanitize_does_not_treat_unrelated_word_stems_as_credentials(string text)
    {
        Assert.Equal(text, PublicIncidentText.Sanitize(text));
    }

    [Fact]
    public void Sanitize_enforces_field_specific_length_limits_for_legacy_values()
    {
        var maximumTitle = new string('t', PublicIncidentText.MaximumTitleLength);
        var maximumImpact = new string('i', PublicIncidentText.MaximumLength);

        Assert.Equal(maximumTitle, PublicIncidentText.SanitizeTitle(maximumTitle));
        Assert.Equal(PublicIncidentText.MissingImpactMessage,
            PublicIncidentText.SanitizeTitle(maximumTitle + "t"));
        Assert.Equal(maximumImpact, PublicIncidentText.SanitizePublicImpact(maximumImpact));
        Assert.Equal(PublicIncidentText.MissingImpactMessage,
            PublicIncidentText.SanitizePublicImpact(maximumImpact + "i"));
        Assert.Equal(PublicIncidentText.MissingImpactMessage,
            PublicIncidentText.Sanitize(new string('x', 1_000_000)));
    }

    [Fact]
    public void Sanitize_fails_closed_when_total_field_work_budget_is_exceeded()
    {
        var text = new string('a', 300_000);

        Assert.Equal(PublicIncidentText.MissingImpactMessage, PublicIncidentText.Sanitize(text, text.Length));
    }

    public static TheoryData<string> UnsafeUnicodeCases { get; } = CreateUnsafeUnicodeCases();

    public static TheoryData<string> ExpandedSensitiveKeyCases { get; } = new()
    {
        "credential", "credentials", "credential2", "accessKey", "accessKeys", "accessKeyId",
        "signingKey", "signingKeys2", "encryptionKey", "clientKey", "consumerKey", "consumerSecret",
        "auth", "authentication", "authorization", "basicAuth", "xAuth", "auth2", "apiKeys2",
        "clientSecrets3", "accessTokens4"
    };

    [Theory]
    [MemberData(nameof(UnsafeUnicodeCases))]
    public void Sanitize_fails_closed_on_control_format_and_default_ignorable_characters(string text)
    {
        var sanitized = PublicIncidentText.Sanitize(text);

        Assert.Equal(PublicIncidentText.MissingImpactMessage, sanitized);
        Assert.DoesNotContain("opaque-unicode-secret", sanitized, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("服务运行正常，影响已解除。")]
    [InlineData("Café latency is normal.")]
    [InlineData("Ｓｔａｔｕｓ Ｏｐｅｒａｔｉｏｎａｌ")]
    [InlineData("Ｓtatus Operational")]
    [InlineData("Сервис работает нормально.")]
    [InlineData("Emoji status 😀 remains operational.")]
    public void Sanitize_preserves_safe_unicode_prose(string text)
    {
        Assert.Equal(text, PublicIncidentText.Sanitize(text));
    }

    [Theory]
    [MemberData(nameof(ExpandedSensitiveKeyCases))]
    public void Sanitize_uses_the_same_expanded_sensitive_key_rules_after_percent_decoding(string key)
    {
        var text = $"{key}: opaque-expanded-key-secret";
        var encoded = PercentEncodeEveryByte(text);

        Assert.Equal("[redacted]", PublicIncidentText.Sanitize(text));
        Assert.Equal(PublicIncidentText.MissingImpactMessage, PublicIncidentText.Sanitize(encoded));
    }

    [Theory]
        [InlineData("https:/example.test/private", "[link removed]")]
    [InlineData("file:/etc/passwd", "[link removed]")]
    [InlineData("file:opaque-file-secret", "[link removed]")]
    [InlineData("file:///etc/passwd", "[link removed]")]
    [InlineData("///example.test/private", "[link removed]")]
    [InlineData("//service/private", "[link removed]")]
    [InlineData("http://[fe80::1%25eth0]/private", "[link removed]")]
    [InlineData("https://bücher.example/privé", "[link removed]")]
    [InlineData("https://user:pass@example.test/private", "[link removed]")]
    [InlineData("db.internal:5432/app", "[link removed]")]
    [InlineData("localhost:8080/private", "[link removed]")]
    [InlineData("https%3A%2F%2Fexample.test%2Fprivate", PublicIncidentText.MissingImpactMessage)]
    [InlineData("https%253A%252F%252Fexample.test%252Fprivate", PublicIncidentText.MissingImpactMessage)]
    public void Sanitize_handles_structured_url_forms_and_encoded_variants(string text, string expected)
    {
        Assert.Equal(expected, PublicIncidentText.Sanitize(text));
    }

    [Theory]
    [InlineData("https:\\\\example.test\\private")]
    [InlineData("\\\\example.test\\private")]
    [InlineData("//example.test\\private")]
    [InlineData("example.test\\private")]
    [InlineData("user:pass@example.test")]
    public void Sanitize_fails_closed_on_ambiguous_authority_like_text(string text)
    {
        Assert.Equal(PublicIncidentText.MissingImpactMessage, PublicIncidentText.Sanitize(text));
    }

    [Theory]
    [InlineData("token/*previous value: secret*/")]
    [InlineData("apiKey/*previous value: secret*/")]
    [InlineData("password/*previous value: secret*/")]
    [InlineData("credentials/*previous value: secret*/")]
    [InlineData("auth/*previous value: secret*/")]
    public void Sanitize_redacts_unquoted_sensitive_keys_with_closed_block_comment_bypass(string text)
    {
        Assert.Equal("[redacted]", PublicIncidentText.Sanitize(text));
    }

    [Fact]
    public void Sanitize_rechecks_output_length_after_url_replacement_expansion()
    {
        var title = string.Concat(Enumerable.Repeat("http://a ", 20));
        var impact = string.Concat(Enumerable.Repeat("http://a ", 160));

        Assert.True(title.Length <= PublicIncidentText.MaximumTitleLength);
        Assert.True(impact.Length <= PublicIncidentText.MaximumLength);
        Assert.Equal(PublicIncidentText.MissingImpactMessage, PublicIncidentText.SanitizeTitle(title));
        Assert.Equal(PublicIncidentText.MissingImpactMessage, PublicIncidentText.SanitizePublicImpact(impact));
    }

    private static TheoryData<string, string[]> CreateCentralizedSensitiveKeyCases()
    {
        var cases = new TheoryData<string, string[]>();
        string[] keys =
        [
            "sessionKey", "masterKey", "deviceKey", "sharedKey", "wrappingKey", "hmacKey", "cryptoKey",
            "passwd", "pwd", "bearer", "jwt", "oauth"
        ];
        string[] suffixes = ["", "Id", "Value", "2"];
        foreach (var key in keys)
        {
            foreach (var suffix in suffixes)
                cases.Add(key + suffix, ["opaque-centralized-secret"]);
        }

        return cases;
    }

    private static TheoryData<string> CreateUnsafeUnicodeCases()
    {
        var cases = new TheoryData<string>();
        int[] codePoints =
        [
            0x0000, 0x00AD, 0x034F, 0x061C, 0x180B, 0x180E, 0x180F, 0x200B, 0x200E, 0x200F,
            0x202A, 0x202B, 0x202C, 0x202D, 0x202E, 0x2060, 0x2061, 0x2062, 0x2063,
            0x2065, 0x2066, 0x2067, 0x2068, 0x2069, 0x206A, 0x206F, 0x3164, 0xFE00, 0xFEFF,
            0xFFA0, 0xFFF0, 0x1BCA0, 0x1D173, 0xE0001, 0xE0020, 0xE0100, 0x10FFFF
        ];

        foreach (var codePoint in codePoints)
        {
            var text = "to" + char.ConvertFromUtf32(codePoint) + "ken: opaque-unicode-secret";
            cases.Add(text);
            cases.Add(PercentEncodeEveryByte(text));
        }

        return cases;
    }

    private static TheoryData<string> CreateCanonicalizedDetectorCases()
    {
        var cases = new TheoryData<string>();
        string[] sensitiveValues =
        [
            "api_key:opaque-canonical-secret",
            "Bearer opaque-canonical-bearer",
            "sk-abcdefghijklmnop",
            "https://user:pass@example.test/private",
            "postgresql://user:pass@db.example.test:5432/app",
            "mongodb+srv://user:pass@cluster.example.test/db",
            "ftp://example.test/private",
            "//example.test/private",
            "person@example.test",
            "12345678-1234-1234-1234-123456789abc",
            "tenant-internal-marker",
            "-----BEGIN PRIVATE KEY-----opaque-pem",
            "AKIAIOSFODNN7EXAMPLE",
            "eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiJqd3QifQ.c2lnbmF0dXJl"
        ];

        foreach (var value in sensitiveValues)
        {
            var fullyEncoded = PercentEncodeEveryByte(value);
            cases.Add(fullyEncoded);
            cases.Add(PercentEncodeAlternateCharacters(value));
            cases.Add(PercentEncodeEveryByte(fullyEncoded));
        }

        return cases;
    }

    private static string PercentEncodeEveryByte(string value) =>
        string.Concat(Encoding.UTF8.GetBytes(value).Select(byteValue => $"%{byteValue:X2}"));

    private static string PercentEncodeAlternateCharacters(string value)
    {
        var output = new StringBuilder(value.Length);
        for (var index = 0; index < value.Length; index++)
        {
            if (index % 2 == 0)
                output.Append($"%{(int)value[index]:X2}");
            else
                output.Append(value[index]);
        }

        return output.ToString();
    }

    private static (string Prefix, string Suffix) SplitSensitiveKey(string key) => key switch
    {
        "token" => ("to", "ken"),
        "apiKey" => ("api", "Key"),
        "password" => ("pass", "word"),
        "refreshToken" => ("refresh", "Token"),
        _ => throw new InvalidOperationException($"Unexpected test key: {key}")
    };
}
