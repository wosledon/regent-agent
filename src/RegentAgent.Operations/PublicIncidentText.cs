using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

[assembly: InternalsVisibleTo("RegentAgent.Operations.Tests")]

namespace RegentAgent.Operations;

internal static class PublicIncidentText
{
    public const int MaximumLength = 2000;
    public const int MaximumTitleLength = 200;
    public const string MissingImpactMessage = "Impact details are being assessed.";

    // Untrusted payloads are bounded before any reconstruction or canonicalization.
    private const int MaximumCommentKeyReconstructionAttempts = 256;
    private const int MaximumWhitespaceSplitKeyWords = 3;
    private const int MaximumWhitespaceSplitKeyCharacters = 64;
    private const int MaximumFieldWorkFactor = 32;
    private const int MaximumFieldWorkOverhead = 4096;
    private const int MaximumFieldWorkCharacters = 262_144;
    private const int MaximumIdnMappingWorkFactor = 32;
    private const int MaximumPercentDecodingRounds = 4;
    private const string PemBeginMarker = "-----BEGIN";

    private static readonly char[] EmailAtSeparators = ['@', '＠', '﹫'];
    private static readonly Dictionary<char, char> CredentialConfusables = new()
    {
        ['А'] = 'A', ['Б'] = 'B', ['В'] = 'B', ['Е'] = 'E', ['К'] = 'K', ['М'] = 'M', ['Н'] = 'H',
        ['О'] = 'O', ['Р'] = 'P', ['С'] = 'C', ['Т'] = 'T', ['У'] = 'Y', ['Х'] = 'X',
        ['І'] = 'I', ['Ј'] = 'J', ['Ѕ'] = 'S', ['а'] = 'a', ['б'] = 'b', ['е'] = 'e', ['о'] = 'o',
        ['р'] = 'p', ['с'] = 'c', ['у'] = 'y', ['х'] = 'x', ['і'] = 'i', ['ј'] = 'j',
        ['ѕ'] = 's', ['ԁ'] = 'd', ['ԛ'] = 'q', ['ӏ'] = 'l',
        ['Բ'] = 'B', ['բ'] = 'b', ['ե'] = 'e', ['ա'] = 'a', ['ր'] = 'r',
        ['Α'] = 'A', ['Β'] = 'B', ['Ε'] = 'E', ['Ζ'] = 'Z', ['Η'] = 'H', ['Ι'] = 'I',
        ['Κ'] = 'K', ['Μ'] = 'M', ['Ν'] = 'N', ['Ο'] = 'O', ['Ρ'] = 'P', ['Τ'] = 'T',
        ['Υ'] = 'Y', ['Χ'] = 'X', ['α'] = 'a', ['ε'] = 'e', ['ι'] = 'i', ['κ'] = 'k',
        ['μ'] = 'm', ['ν'] = 'v', ['ο'] = 'o', ['ρ'] = 'p', ['τ'] = 't', ['υ'] = 'u',
        ['χ'] = 'x', ['ϲ'] = 'c'
    };

    private static readonly Regex CompactJwsCandidate = new(
        """(?<![A-Za-z0-9_-])[A-Za-z0-9_-][A-Za-z0-9_=-]*(?:\.[A-Za-z0-9_=-]*){2,}(?![A-Za-z0-9_-])""",
        RegexOptions.CultureInvariant);
    private static readonly Regex InternalMarker = new(
        """\b(?:tenants?|tokens?|secrets?|passwords?|api[_-]?(?:keys?|tokens?)|id[_-]?tokens?|access[_-]?tokens?|refresh[_-]?tokens?)[_-][A-Za-z0-9][A-Za-z0-9_-]*\b""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex CommonToken = new(
        """\b(?:sk|ghp|github_pat|xox[baprs])[-_]?[A-Za-z0-9_-]{8,}\b""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex EmailAddress = new(
        """\b[A-Z0-9._%+-]+@[A-Z0-9.-]+\.[A-Z]{2,}\b""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex GuidValue = new(
        """\b[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}\b""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex CloudAccessKeyId = new(
        """(?:AKIA|ASIA)[A-Z0-9]{16}""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly HashSet<string> SensitiveKeyComponents = new(StringComparer.Ordinal)
    {
        "tenant", "tenants", "token", "tokens", "secret", "secrets", "password", "passwords",
        "passphrase", "passphrases", "credential", "credentials", "auth", "auths",
        "authentication", "authorization", "authorizations", "apikey", "apikeys", "accesskey",
        "accesskeys", "signingkey", "signingkeys", "encryptionkey", "encryptionkeys", "clientkey",
        "clientkeys", "consumerkey", "consumerkeys", "privatekey", "privatekeys", "sessionkey",
        "sessionkeys", "masterkey", "masterkeys", "devicekey", "devicekeys", "sharedkey", "sharedkeys",
        "wrappingkey", "wrappingkeys", "hmackey", "hmackeys", "cryptokey", "cryptokeys", "passwd",
        "passwds", "pwd", "pwds", "bearer", "bearers", "jwt", "jwts", "oauth", "clave"
    };
    private static readonly string[] SensitiveCompoundKeyMarkers =
    [
        "apikey", "accesskey", "signingkey", "encryptionkey", "clientkey", "consumerkey", "privatekey",
        "sessionkey", "masterkey", "devicekey", "sharedkey", "wrappingkey", "hmackey", "cryptokey",
        "accesstoken", "refreshtoken", "idtoken", "clientsecret", "consumersecret"
    ];
    private static readonly Regex SensitiveCompoundKeyPattern = new(
        string.Join("|", SensitiveCompoundKeyMarkers.Select(Regex.Escape)),
        RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly Regex SensitiveKeySuffixPattern = new(
        "(?:tenantid|token|secret|password|passphrase|credential|authorization|authentication|passwd|pwd|bearer|jwt|oauth)(?:id|value)?s?[0-9]*$",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly string[] NativeSensitiveKeyMarkers =
    [
        "密码", "口令", "密钥", "私钥", "令牌", "秘密", "凭据", "凭证", "认证", "授权",
        "パスワード", "暗証", "合言葉", "비밀번호", "비번", "كلمة", "كلمه", "סיסמה", "סיסמא",
        "contraseña", "contrasena", "lösenord", "losenord", "пароль", "токен", "ключ", "секрет",
        "учетныеданные", "учётныеданные", "авторизац", "аутентификац", "κωδικ", "διακριτικ", "μυστικ", "κλειδι"
    ];

    // Only reviewed operational labels may use assignment punctuation in non-ASCII
    // prose. Unknown labels fail closed instead of relying on the value's script or punctuation.
    private static readonly HashSet<string> ReviewedSafeAssignmentKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "status", "impact", "service", "state", "health", "summary", "message", "details", "time",
        "updated", "severity", "cafe", "naive", "服务运行正常", "状态", "服务", "影响", "摘要", "消息",
        "详情", "时间", "更新", "严重性", "状態", "サービス", "影響", "概要", "メッセージ", "詳細",
        "時刻", "更新日時", "重大度", "상태", "서비스", "영향", "요약", "메시지", "세부정보", "시간",
        "업데이트", "심각도", "الحالة", "الخدمة", "التأثير", "الملخص", "الرسالة", "التفاصيل",
        "الوقت", "التحديث", "الشدة", "מצב", "שירות", "השפעה", "סיכום", "הודעה", "פרטים", "זמן",
        "עדכון", "חומרה", "estado", "servicio", "impacto", "resumen", "mensaje", "detalles",
        "hora", "actualizado", "gravedad", "tjänst", "påverkan", "sammanfattning", "meddelande",
        "detaljer", "tid", "uppdaterad", "allvarlighetsgrad", "статус", "состояние", "сервис",
        "влияние", "описание", "детали", "время", "обновлено", "серьезность", "срочность"
    };

    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private static readonly IdnMapping Idn = new();

    public static string RequiredPublicImpact(string? value)
    {
        var normalized = value?.Trim() ?? string.Empty;
        if (normalized.Length == 0 || normalized.Length > MaximumLength)
            throw OpsValidation.InvalidArgument($"Public impact is required and must be at most {MaximumLength} characters.");
        if (value is not null && ContainsUnsafeUnicode(value))
            throw OpsValidation.InvalidArgument("Public impact must not contain invisible formatting characters.");

        var sanitized = SanitizePublicImpact(normalized);
        if (sanitized.Any(char.IsControl))
            throw OpsValidation.InvalidArgument("Public impact must not contain control characters.");
        return sanitized;
    }

    public static string Sanitize(string? value) => Sanitize(value, MaximumLength);

    public static string SanitizeTitle(string? value) => Sanitize(value, MaximumTitleLength);

    public static string SanitizePublicImpact(string? value) => Sanitize(value, MaximumLength);

    public static string Sanitize(string? value, int maximumLength)
    {
        if (maximumLength <= 0) throw new ArgumentOutOfRangeException(nameof(maximumLength));
        if (value is null || value.Length == 0 || value.Length > maximumLength || ContainsUnsafeUnicode(value))
            return MissingImpactMessage;

        var normalized = value.Trim();
        if (normalized.Length == 0) return MissingImpactMessage;
        if (ContainsHardFailCredential(normalized)) return MissingImpactMessage;

        var work = new SanitizationWorkBudget(normalized.Length);
        if (ContainsAmbiguousUnicodeCredential(normalized, work)) return MissingImpactMessage;
        if (ContainsMalformedEncodedAssignment(normalized, work)) return MissingImpactMessage;
        normalized = RedactBearerCredentials(normalized, work, out var generatedMarkers);
        if (work.IsExceeded) return MissingImpactMessage;
        normalized = RedactSensitiveAssignments(normalized, work, generatedMarkers);
        if (work.IsExceeded) return maximumLength >= "[redacted]".Length ? "[redacted]" : MissingImpactMessage;
        if (ContainsMalformedPercentAuthority(normalized, work)) return MissingImpactMessage;
        // Compact JWS segments can also be syntactically valid DNS labels; redact
        // the more specific credential shape before applying authority rules.
        normalized = RedactCompactJws(normalized);
        normalized = RedactUrls(normalized, work, out var ambiguousAuthority);
        if (work.IsExceeded || ambiguousAuthority || ContainsSensitivePercentCanonicalization(normalized, work))
            return MissingImpactMessage;
        normalized = InternalMarker.Replace(normalized, "[redacted]");
        normalized = CommonToken.Replace(normalized, "[redacted]");
        normalized = EmailAddress.Replace(normalized, "[redacted]");
        normalized = GuidValue.Replace(normalized, "[redacted]");
        if (normalized.Length > maximumLength
            || work.IsExceeded
            || ContainsAnyDetector(normalized, work, allowCompleteRedactionMarker: true)
            || HasResidualEscapeFragment(normalized))
            return MissingImpactMessage;
        return string.IsNullOrWhiteSpace(normalized) ? MissingImpactMessage : normalized;
    }

    private static bool ContainsUnsafeUnicode(string text)
    {
        for (var index = 0; index < text.Length; index++)
        {
            var character = text[index];
            if (char.IsHighSurrogate(character))
            {
                if (index + 1 >= text.Length || !char.IsLowSurrogate(text[index + 1])) return true;
                if (IsUnsafeRune(new Rune(character, text[index + 1]))) return true;
                index++;
                continue;
            }

            if (char.IsLowSurrogate(character) || IsUnsafeRune(new Rune(character))) return true;
        }

        return false;
    }

    private static bool ContainsAmbiguousUnicodeCredential(string text, SanitizationWorkBudget work)
    {
        var hasNonAscii = false;
        foreach (var character in text)
        {
            if (character <= 127) continue;
            hasNonAscii = true;
            break;
        }

        if (!hasNonAscii) return false;
        for (var index = 0; index < text.Length; index++)
        {
            if (!work.TryConsume()) return true;
            if (TryReadAmbiguousUnicodeBearer(text, index, work)
                || TryReadAmbiguousUnicodeKey(text, index, work))
                return true;
        }

        return false;
    }

    private static bool TryReadAmbiguousUnicodeBearer(string text, int start, SanitizationWorkBudget work)
    {
        // NFKC can compose decomposed accents or expand compatibility letters into
        // the six-character keyword, so bound and normalize the complete token.
        const int maximumCandidateCharacters = 16;
        if (start > 0 && IsWordCharacter(text[start - 1])) return false;

        var end = start;
        var hasNonAscii = false;
        while (end < text.Length && end - start < maximumCandidateCharacters
               && (char.IsLetter(text[end]) || IsCombiningMark(text[end])))
        {
            hasNonAscii |= text[end] > 127;
            end++;
        }

        if (!hasNonAscii || end >= text.Length || !char.IsWhiteSpace(text[end])) return false;
        if (!work.TryConsume(end - start)) return true;

        var candidateText = text.AsSpan(start, end - start).ToString();
        var normalized = MapBearerConfusables(candidateText.Normalize(NormalizationForm.FormKC));
        var folded = RemoveDiacritics(normalized);
        if (folded.Equals("Bearer", StringComparison.OrdinalIgnoreCase)) return true;

        return ContainsMixedCredentialScripts(candidateText) && HasBearerConfusableShape(folded);
    }

    private static bool HasBearerConfusableShape(string candidate)
    {
        const string bearer = "bearer";
        if (candidate.Length != bearer.Length) return false;

        var matches = 0;
        for (var index = 0; index < bearer.Length; index++)
        {
            if (char.ToLowerInvariant(candidate[index]) == bearer[index]) matches++;
        }

        return matches >= bearer.Length - 1;
    }

    private static bool TryReadAmbiguousUnicodeKey(string text, int start, SanitizationWorkBudget work)
    {
        string key;
        int afterKey;
        if (text[start] is '"' or '\'')
        {
            var quote = text[start];
            var probe = start + 1;
            while (probe < text.Length && probe - start <= MaximumWhitespaceSplitKeyCharacters + 2)
            {
                if (text[probe] == '\\')
                {
                    probe += 2;
                    continue;
                }

                if (text[probe] == quote) break;
                probe++;
            }

            if (probe >= text.Length || text[probe] != quote
                || !TryReadQuotedString(text, start, out key, out afterKey))
                return false;
            if (!work.TryConsume(afterKey - start)) return true;
        }
        else
        {
            if (!IsPotentialKeyCharacter(text[start])
                || (start > 0 && (IsPotentialKeyCharacter(text[start - 1])
                                  || IsDnsDotSeparator(text[start - 1]))))
                return false;

            var keyEnd = start;
            var keyCharacters = 0;
            var wordCount = 0;
            var keyBuilder = new StringBuilder();
            while (true)
            {
                if (keyEnd >= text.Length || !IsPotentialKeyCharacterAt(text, keyEnd)) break;
                var wordStart = keyEnd;
                while (keyEnd < text.Length && IsPotentialKeyCharacterAt(text, keyEnd))
                {
                    if (++keyCharacters > MaximumWhitespaceSplitKeyCharacters) return false;
                    if (!work.TryConsume()) return true;
                    keyEnd++;
                }

                keyBuilder.Append(text, wordStart, keyEnd - wordStart);
                wordCount++;
                while (keyEnd < text.Length && char.IsWhiteSpace(text[keyEnd]))
                {
                    if (!work.TryConsume()) return true;
                    keyEnd++;
                }

                if (wordCount >= MaximumWhitespaceSplitKeyWords
                    || keyEnd >= text.Length
                    || !IsPotentialKeyCharacterAt(text, keyEnd))
                    break;
                keyBuilder.Append(' ');
            }

            key = keyBuilder.ToString();
            afterKey = keyEnd;
        }

        if (key.Length == 0
            || key.Count(character => !char.IsWhiteSpace(character)) > MaximumWhitespaceSplitKeyCharacters)
            return false;

        return ContainsNonAscii(key)
            ? TryReadAmbiguousUnicodeAssignment(text, start, key, afterKey, work)
            : TryReadAmbiguousUnicodeCommentSplitKey(text, start, work);
    }

    private static bool TryReadAmbiguousUnicodeAssignment(string text, int start, string key, int afterKey,
        SanitizationWorkBudget work)
    {
        if (TryReadAmbiguousUnicodeAssignmentSeparator(text, afterKey, work, out var separator))
            return separator >= text.Length || IsAmbiguousUnicodeKey(key, work);

        return !work.IsExceeded && TryReadAmbiguousUnicodeCommentSplitKey(text, start, work);
    }

    private static bool TryReadAmbiguousUnicodeAssignmentSeparator(string text, int start,
        SanitizationWorkBudget work, out int separator)
    {
        separator = -1;
        var index = start;
        while (true)
        {
            while (index < text.Length && char.IsWhiteSpace(text[index]))
            {
                if (!work.TryConsume()) return true;
                index++;
            }

            if (index >= text.Length) return false;
            if (StartsBearerCommentSyntax(text, index))
            {
                if (!TrySkipBearerComment(text, ref index, work))
                {
                    separator = text.Length;
                    return true;
                }

                continue;
            }

            if (!IsAssignmentSeparator(text[index])) return false;
            separator = index;
            return true;
        }
    }

    private static bool TryReadAmbiguousUnicodeCommentSplitKey(string text, int start,
        SanitizationWorkBudget work)
    {
        if (start >= text.Length || text[start] is '"' or '\'') return false;

        var index = start;
        var keyCharacters = 0;
        var wordCount = 0;
        var atWordStart = true;
        var observedUnicodeCommentSyntax = false;
        var keyBuilder = new StringBuilder();
        while (index < text.Length)
        {
            if (char.IsWhiteSpace(text[index]))
            {
                if (!work.TryConsume()) return true;
                keyBuilder.Append(' ');
                atWordStart = true;
                index++;
                continue;
            }

            if (StartsBearerCommentSyntax(text, index))
            {
                observedUnicodeCommentSyntax |= HasNonAsciiBearerCommentSyntax(text, index);
                if (!TrySkipBearerComment(text, ref index, work))
                    return observedUnicodeCommentSyntax || ContainsNonAscii(keyBuilder.ToString());
                continue;
            }

            if (IsAssignmentSeparator(text[index]))
            {
                if (observedUnicodeCommentSyntax) return true;
                var key = keyBuilder.ToString();
                return ContainsNonAscii(key) && IsAmbiguousUnicodeKey(key, work);
            }

            if (!IsUnicodeKeyWordCharacterAt(text, index)) return false;
            if (atWordStart)
            {
                if (++wordCount > MaximumWhitespaceSplitKeyWords) return false;
                atWordStart = false;
            }

            if (++keyCharacters > MaximumWhitespaceSplitKeyCharacters) return false;
            if (!work.TryConsume()) return true;
            keyBuilder.Append(text[index++]);
        }

        return false;
    }

    private static bool IsUnicodeKeyWordCharacterAt(string text, int index) =>
        IsPotentialKeyCharacter(text[index]) || IsEmbeddedUnicodeKeyPunctuation(text, index);

    private static bool IsAmbiguousUnicodeKey(string key, SanitizationWorkBudget work)
    {
        if (!work.TryConsume(key.Length)) return true;
        var normalized = key.Normalize(NormalizationForm.FormKC);
        if (normalized.All(char.IsAscii)) return IsSensitiveKey(normalized, work);
        if (ContainsMixedCredentialScripts(normalized)) return true;
        if (IsNativeSensitiveKey(normalized)) return true;

        var confusable = MapCredentialConfusables(normalized);
        if (confusable.All(char.IsAscii)
            && (IsSensitiveKey(confusable, work) || ContainsSensitiveKeyFragment(confusable)))
            return true;

        if (ContainsOnlyLatinLetters(normalized))
        {
            var folded = RemoveDiacritics(confusable);
            if (folded.All(char.IsAscii)
                && (IsSensitiveKey(folded, work) || ContainsSensitiveKeyFragment(folded)))
                return true;
        }

        return !IsReviewedSafeAssignmentKey(normalized);
    }

    private static bool IsNativeSensitiveKey(string key) =>
        NativeSensitiveKeyMarkers.Any(marker => key.Contains(marker, StringComparison.OrdinalIgnoreCase));

    private static bool IsReviewedSafeAssignmentKey(string key)
    {
        if (ReviewedSafeAssignmentKeys.Contains(key)) return true;
        return ContainsOnlyLatinLetters(key) && ReviewedSafeAssignmentKeys.Contains(RemoveDiacritics(key));
    }

    private static bool ContainsSensitiveKeyFragment(string key) =>
        key.Contains("key", StringComparison.OrdinalIgnoreCase)
        || SensitiveKeyComponents.Any(component => key.Contains(component, StringComparison.OrdinalIgnoreCase));

    private static bool ContainsOnlyLatinLetters(string text)
    {
        var hasLetter = false;
        foreach (var rune in text.EnumerateRunes())
        {
            if (!Rune.IsLetter(rune)) continue;
            hasLetter = true;
            if (rune.Value >= 0x80 && !IsLatinRune(rune.Value)) return false;
        }

        return hasLetter;
    }

    private static string RemoveDiacritics(string text)
    {
        var decomposed = text.Normalize(NormalizationForm.FormD);
        var output = new StringBuilder(decomposed.Length);
        foreach (var character in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) is UnicodeCategory.NonSpacingMark
                or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark)
                continue;
            output.Append(character);
        }

        return output.ToString();
    }

    private static bool IsPotentialKeyCharacter(char character) =>
        IsKeyCharacter(character) || IsCombiningMark(character) || character is '＿' or '．' or '＂' or '＇';

    private static bool IsPotentialKeyCharacterAt(string text, int index) =>
        IsPotentialKeyCharacter(text[index]) || IsEmbeddedUnicodeKeyPunctuation(text, index);

    private static bool IsEmbeddedUnicodeKeyPunctuation(string text, int index) =>
        index > 0
        && index + 1 < text.Length
        && IsUnicodeKeyPunctuation(text[index])
        && IsPotentialKeyCharacter(text[index - 1])
        && IsPotentialKeyCharacter(text[index + 1]);

    private static bool IsUnicodeKeyPunctuation(char character) =>
        CharUnicodeInfo.GetUnicodeCategory(character) is UnicodeCategory.DashPunctuation
            or UnicodeCategory.ConnectorPunctuation;

    private static bool IsCombiningMark(char character) =>
        CharUnicodeInfo.GetUnicodeCategory(character) is UnicodeCategory.NonSpacingMark
            or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark;

    private static bool ContainsNonAscii(string text)
    {
        foreach (var character in text)
        {
            if (character > 127) return true;
        }

        return false;
    }

    private static string MapCredentialConfusables(string text)
    {
        var output = new StringBuilder(text.Length);
        foreach (var character in text)
            output.Append(CredentialConfusables.TryGetValue(character, out var mapped) ? mapped : character);
        return output.ToString();
    }

    private static string MapBearerConfusables(string text)
    {
        var output = new StringBuilder(text.Length);
        foreach (var character in text)
        {
            // Cyrillic and Greek rho are p-shaped, but native Bearer spellings use
            // them for the r sound. Keep this policy local to Bearer detection.
            if (character is 'р' or 'ρ') output.Append('r');
            else output.Append(CredentialConfusables.TryGetValue(character, out var mapped) ? mapped : character);
        }

        return output.ToString();
    }

    private static bool ContainsMixedCredentialScripts(string text)
    {
        var latin = false;
        var cyrillic = false;
        var greek = false;
        var other = false;
        foreach (var rune in text.EnumerateRunes())
        {
            if (!Rune.IsLetter(rune)) continue;
            if (rune.Value < 0x80 || IsLatinRune(rune.Value)) latin = true;
            else if (IsCyrillicRune(rune.Value)) cyrillic = true;
            else if (IsGreekRune(rune.Value)) greek = true;
            else other = true;
        }

        return (latin ? 1 : 0) + (cyrillic ? 1 : 0) + (greek ? 1 : 0) + (other ? 1 : 0) > 1;
    }

    private static bool IsLatinRune(int value) =>
        value is >= 0x00C0 and <= 0x02AF or >= 0x1E00 and <= 0x1EFF or >= 0xAB30 and <= 0xAB6F;

    private static bool IsCyrillicRune(int value) =>
        value is >= 0x0400 and <= 0x052F or >= 0x2DE0 and <= 0x2DFF or >= 0xA640 and <= 0xA69F;

    private static bool IsGreekRune(int value) => value is >= 0x0370 and <= 0x03FF or >= 0x1F00 and <= 0x1FFF;

    private static bool IsUnsafeRune(Rune rune)
    {
        // Structural whitespace is consumed as syntax by the detectors. Invisible
        // formatting and every non-whitespace control remain fail-closed.
        if (rune.Value is 0x0009 or 0x000A or 0x000D or 0x0085 or 0x2028 or 0x2029) return false;
        var category = CharUnicodeInfo.GetUnicodeCategory(rune.Value);
        return category is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.Surrogate
            or UnicodeCategory.OtherNotAssigned or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator
            || IsDefaultIgnorable(rune.Value)
            || IsNoncharacter(rune.Value);
    }

    private static bool IsDefaultIgnorable(int value) => value is
        0x00AD or 0x034F or 0x061C
        or >= 0x115F and <= 0x1160
        or >= 0x17B4 and <= 0x17B5
        or >= 0x180B and <= 0x180F
        or >= 0x200B and <= 0x200F
        or >= 0x202A and <= 0x202E
        or >= 0x2060 and <= 0x206F
        or 0x3164
        or >= 0xFE00 and <= 0xFE0F
        or 0xFEFF or 0xFFA0
        or >= 0xFFF0 and <= 0xFFFB
        or >= 0x1BCA0 and <= 0x1BCA3
        or >= 0x1D173 and <= 0x1D17A
        or >= 0xE0000 and <= 0xE0FFF;

    private static bool IsNoncharacter(int value) =>
        value is >= 0xFDD0 and <= 0xFDEF || (value & 0xFFFF) is 0xFFFE or 0xFFFF;

    private static bool ContainsHardFailCredential(string text) =>
        // Truncated and whitespace-varied PEM headers still identify credential material.
        ContainsPemBeginMarker(text) || CloudAccessKeyId.IsMatch(text);

    private static bool ContainsPemBeginMarker(string text)
    {
        if (text.Contains(PemBeginMarker, StringComparison.OrdinalIgnoreCase)) return true;

        var matched = 0;
        foreach (var rune in text.EnumerateRunes())
        {
            if (rune.Value < 0x80)
            {
                if (TryMatchPemCharacter((char)rune.Value, ref matched)) return true;
                continue;
            }

            // IDNA dot separators normalize to themselves and cannot form any PEM
            // marker character. Avoid allocating a normalized string for every dot
            // in an untrusted host-like token.
            if (rune.Value <= char.MaxValue && IsDnsDotSeparator((char)rune.Value))
            {
                matched = 0;
                continue;
            }

            // Normalize one rune at a time so compatibility forms cannot expand the
            // work or memory required for an untrusted field.
            foreach (var character in rune.ToString().Normalize(NormalizationForm.FormKC))
            {
                if (TryMatchPemCharacter(character, ref matched)) return true;
            }
        }

        return false;
    }

    private static bool TryMatchPemCharacter(char character, ref int matched)
    {
        if (char.IsWhiteSpace(character)) return false;
        var candidate = IsPemHyphen(character) ? '-' : character;
        if (char.ToUpperInvariant(candidate) == PemBeginMarker[matched]) matched++;
        else matched = candidate == '-' ? 1 : 0;
        return matched == PemBeginMarker.Length;
    }

    private static bool IsPemHyphen(char character) =>
        character == '-'
        || (character > 127
            && (CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.DashPunctuation
                || character is '−' or '˗'));

    private static bool ContainsAnyDetector(string text, SanitizationWorkBudget work,
        bool allowCompleteRedactionMarker = false) =>
        ContainsUnsafeUnicode(text)
        || ContainsHardFailCredential(text)
        || ContainsAmbiguousUnicodeCredential(text, work)
        || ContainsStructuredSecret(text, work, allowCompleteRedactionMarker)
        || CommonToken.IsMatch(text)
        || ContainsUrl(text, work)
        || EmailAddress.IsMatch(text)
        || GuidValue.IsMatch(text)
        || InternalMarker.IsMatch(text);

    private static bool ContainsUrl(string text, SanitizationWorkBudget work)
    {
        for (var index = 0; index < text.Length; index++)
        {
            if (char.IsAsciiDigit(text[index]) && TryReadClockToken(text, index, work, out var clockEnd))
            {
                index = clockEnd - 1;
                continue;
            }

            if (TryReadUrl(text, index, work, out _, out _)) return true;
        }

        return false;
    }

    private static string RedactUrls(string text, SanitizationWorkBudget work, out bool ambiguousAuthority)
    {
        ambiguousAuthority = false;
        var output = new StringBuilder(text.Length);
        for (var index = 0; index < text.Length;)
        {
            if (!work.TryConsume())
            {
                ambiguousAuthority = true;
                return string.Empty;
            }

            if (char.IsAsciiDigit(text[index]) && TryReadClockToken(text, index, work, out var clockEnd))
            {
                output.Append(text, index, clockEnd - index);
                index = clockEnd;
                continue;
            }

            if (!TryReadUrl(text, index, work, out var end, out var ambiguous))
            {
                output.Append(text[index++]);
                continue;
            }

            if (ambiguous)
            {
                ambiguousAuthority = true;
                return string.Empty;
            }

            output.Append("[link removed]");
            index = end;
        }

        return output.ToString();
    }

    private static bool TryReadUrl(string text, int start, SanitizationWorkBudget work, out int end, out bool ambiguous)
    {
        end = start;
        ambiguous = false;
        if (start >= text.Length || !IsUrlTokenBoundary(text, start)) return false;
        if (char.IsAsciiDigit(text[start]) && TryReadClockToken(text, start, work, out _)) return false;
        if (TryReadBareIpToken(text, start, work, out end, out ambiguous)) return true;

        if (IsAsciiLetter(text[start]))
        {
            var colon = start + 1;
            while (colon < text.Length && IsSchemeCharacter(text[colon]))
            {
                if (!work.TryConsume())
                {
                    end = text.Length;
                    ambiguous = true;
                    return true;
                }

                colon++;
            }

            if (colon < text.Length && text[colon] == ':')
            {
                var scheme = text[start..colon];
                if (scheme.Length > 0 && IsDnsDotSeparator(scheme[^1]))
                {
                    if (TryReadBareAuthority(text, start, work, out end, out ambiguous)) return true;
                    end = ReadUrlTokenEnd(text, start, work);
                    ambiguous = true;
                    return true;
                }

                var valueStart = colon + 1;
                if (IsStructuredOnlyAuthorityCandidate(scheme, work)
                    && (valueStart >= text.Length || char.IsWhiteSpace(text[valueStart])))
                {
                    end = ReadUrlTokenEnd(text, start, work);
                    ambiguous = true;
                    return true;
                }

                if (valueStart >= text.Length) return false;
                if (text[valueStart] == '\\')
                {
                    end = ReadUrlTokenEnd(text, start, work);
                    ambiguous = true;
                    return true;
                }

                if (!char.IsWhiteSpace(text[valueStart]))
                {
                    end = ReadUrlTokenEnd(text, start, work);
                    var token = text[start..end];
                    if (TryValidateAbsoluteUrlToken(token, out ambiguous))
                    {
                        // CPU utilization remains prose even though System.Uri accepts
                        // it as an opaque absolute URI.
                        if (IsKnownProseNumericColonToken(token, scheme)) return false;
                        return true;
                    }

                    if (!ambiguous && IsOrdinaryNumericColonToken(token, scheme)) return false;
                    if (!ambiguous && IsOpaqueUrlScheme(scheme)) return true;
                    ambiguous = true;
                    return true;
                }
            }
        }

        if (text[start] == '/' && start + 1 < text.Length && text[start + 1] == '/')
        {
            end = ReadUrlTokenEnd(text, start, work);
            if (end - start <= 2) return false;
            var valid = TryValidateProtocolRelativeToken(text[start..end], work, out ambiguous);
            if (!valid) ambiguous = true;
            return true;
        }

        if (text[start] == '\\' && start + 1 < text.Length && text[start + 1] == '\\')
        {
            end = ReadUrlTokenEnd(text, start, work);
            ambiguous = true;
            return true;
        }

        return TryReadBareAuthority(text, start, work, out end, out ambiguous);
    }

    private static bool TryValidateProtocolRelativeToken(string token, SanitizationWorkBudget work,
        out bool ambiguous)
    {
        ambiguous = token.Contains('\\');
        if (ambiguous) return false;
        if (token.StartsWith("///", StringComparison.Ordinal)) return true;

        var authorityEnd = token.IndexOfAny(['/', '?', '#'], 2);
        if (authorityEnd < 0) authorityEnd = token.Length;
        var authority = token[2..authorityEnd];
        if (authority.Length == 0) return false;
        if (ContainsAuthorityLexicalSeparator(authority))
        {
            ambiguous = true;
            return false;
        }

        if (authorityEnd < token.Length || authority.Contains('@') || authority.StartsWith('[')) return true;

        var colon = authority.LastIndexOf(':');
        if (colon > 0 && authority[(colon + 1)..].All(char.IsAsciiDigit)) return true;
        return LooksLikeHost(authority, work)
            || IsAlternateIpv4Host(authority)
            || Uri.CheckHostName(authority) == UriHostNameType.Dns;
    }

    private static bool TryValidateAbsoluteUrlToken(string token, out bool ambiguous)
    {
        ambiguous = token.Contains('\\');
        if (ambiguous) return false;

        var colon = token.IndexOf(':');
        var at = token.IndexOf('@');
        if (colon > 0 && at > colon && !IsOpaqueUrlScheme(token[..colon])
            && !token[(colon + 1)..].StartsWith("//", StringComparison.Ordinal))
        {
            ambiguous = true;
            return false;
        }

        if (Uri.TryCreate(token, UriKind.Absolute, out _)) return true;

        // Uri rejects some otherwise unambiguous network forms (notably IPv6 zone
        // IDs and empty-authority triple-slash paths), so retain a lexical fail-closed
        // fallback only for structured scheme/network-path prefixes.
        return token.StartsWith("//", StringComparison.Ordinal)
            || HasSchemeNetworkPath(token);
    }

    private static bool HasSchemeNetworkPath(string token)
    {
        var colon = token.IndexOf(':');
        if (colon <= 0 || colon + 1 >= token.Length) return false;
        if (!IsAsciiLetter(token[0])) return false;
        for (var index = 1; index < colon; index++)
        {
            if (!IsSchemeCharacter(token[index])) return false;
        }

        return token[colon + 1] == '/';
    }

    private static bool IsKnownProseNumericColonToken(string token, string scheme) =>
        scheme.Equals("cpu", StringComparison.OrdinalIgnoreCase) && IsNumericColonPayload(token, scheme);

    private static bool IsOrdinaryNumericColonToken(string token, string scheme)
    {
        if (IsOpaqueUrlScheme(scheme)
            || scheme.Equals("http", StringComparison.OrdinalIgnoreCase)
            || scheme.Equals("https", StringComparison.OrdinalIgnoreCase)
            || scheme.Equals("javascript", StringComparison.OrdinalIgnoreCase)
            || scheme.Equals("tel", StringComparison.OrdinalIgnoreCase)
            || scheme.Equals("urn", StringComparison.OrdinalIgnoreCase))
            return false;

        return IsNumericColonPayload(token, scheme);
    }

    private static bool IsNumericColonPayload(string token, string scheme)
    {
        var payload = token[(scheme.Length + 1)..];
        var hasDigit = false;
        foreach (var character in payload)
        {
            if (char.IsAsciiDigit(character))
            {
                hasDigit = true;
                continue;
            }

            if (character is not ('.' or ',' or '%')) return false;
        }

        return hasDigit;
    }

    private static bool IsOpaqueUrlScheme(string scheme) => scheme.Equals("file", StringComparison.OrdinalIgnoreCase)
        || scheme.Equals("mailto", StringComparison.OrdinalIgnoreCase)
        || scheme.Equals("data", StringComparison.OrdinalIgnoreCase)
        || scheme.Equals("jdbc", StringComparison.OrdinalIgnoreCase)
        || scheme.Equals("postgresql", StringComparison.OrdinalIgnoreCase)
        || scheme.Equals("postgres", StringComparison.OrdinalIgnoreCase)
        || scheme.Equals("mysql", StringComparison.OrdinalIgnoreCase)
        || scheme.Equals("mariadb", StringComparison.OrdinalIgnoreCase)
        || scheme.Equals("mongodb", StringComparison.OrdinalIgnoreCase)
        || scheme.Equals("redis", StringComparison.OrdinalIgnoreCase)
        || scheme.Equals("rediss", StringComparison.OrdinalIgnoreCase)
        || scheme.Equals("mssql", StringComparison.OrdinalIgnoreCase)
        || scheme.Equals("sqlserver", StringComparison.OrdinalIgnoreCase)
        || scheme.Equals("oracle", StringComparison.OrdinalIgnoreCase)
        || scheme.Equals("ftp", StringComparison.OrdinalIgnoreCase)
        || scheme.Equals("ftps", StringComparison.OrdinalIgnoreCase)
        || scheme.Equals("sftp", StringComparison.OrdinalIgnoreCase)
        || scheme.Equals("ssh", StringComparison.OrdinalIgnoreCase)
        || scheme.Equals("ws", StringComparison.OrdinalIgnoreCase)
        || scheme.Equals("wss", StringComparison.OrdinalIgnoreCase);

    private static bool TryReadClockToken(string text, int start, SanitizationWorkBudget work, out int end)
    {
        end = start;
        if (!TryReadTwoDigitClockPart(text, start, 23, out var hourEnd)) return false;
        if (hourEnd >= text.Length || text[hourEnd] != ':') return false;
        if (!TryReadTwoDigitClockPart(text, hourEnd + 1, 59, out var minuteEnd)) return false;

        var cursor = minuteEnd;
        if (cursor < text.Length && text[cursor] == ':')
        {
            if (!TryReadTwoDigitClockPart(text, cursor + 1, 59, out var secondEnd)) return false;
            cursor = secondEnd;
            if (cursor < text.Length && text[cursor] == '.')
            {
                var fractionStart = ++cursor;
                while (cursor < text.Length && char.IsAsciiDigit(text[cursor]) && cursor - fractionStart < 7)
                    cursor++;
                if (cursor == fractionStart || (cursor < text.Length && char.IsAsciiDigit(text[cursor]))) return false;
            }
        }

        if (cursor < text.Length && text[cursor] is 'Z' or 'z')
        {
            cursor++;
        }
        else if (cursor < text.Length && text[cursor] is '+' or '-')
        {
            if (!TryReadTwoDigitClockPart(text, cursor + 1, 23, out var offsetHourEnd)
                || offsetHourEnd >= text.Length
                || text[offsetHourEnd] != ':'
                || !TryReadTwoDigitClockPart(text, offsetHourEnd + 1, 59, out var offsetEnd))
                return false;
            cursor = offsetEnd;
        }

        if (!IsClockTokenBoundary(text, cursor)) return false;
        if (!work.TryConsume(cursor - start)) return false;
        end = cursor;
        return true;
    }

    private static bool TryReadTwoDigitClockPart(string text, int start, int maximum, out int end)
    {
        end = start;
        if (start + 1 >= text.Length || !char.IsAsciiDigit(text[start]) || !char.IsAsciiDigit(text[start + 1]))
            return false;
        var value = (text[start] - '0') * 10 + text[start + 1] - '0';
        if (value > maximum) return false;
        end = start + 2;
        return true;
    }

    private static bool IsClockTokenBoundary(string text, int index)
    {
        if (index >= text.Length || char.IsWhiteSpace(text[index])) return true;
        if (text[index] is ',' or ';' or '.' or '!' or ')' or ']' or '}' or '>' or '\'' or '"' or '`')
            return IsTerminalClockPunctuation(text, index);
        return text[index] > 127
            && CharUnicodeInfo.GetUnicodeCategory(text[index]) is UnicodeCategory.DashPunctuation
                or UnicodeCategory.OpenPunctuation or UnicodeCategory.ClosePunctuation
                or UnicodeCategory.InitialQuotePunctuation or UnicodeCategory.FinalQuotePunctuation
                or UnicodeCategory.OtherPunctuation
            && IsTerminalClockPunctuation(text, index);
    }

    private static bool IsTerminalClockPunctuation(string text, int index)
    {
        if (index + 1 >= text.Length) return true;
        var next = text[index + 1];
        return char.IsWhiteSpace(next)
            || next is '<' or '>' or '"' or '\'' or '`' or ',' or ';' or ')' or ']' or '}';
    }

    private static bool TryReadBareIpToken(string text, int start, SanitizationWorkBudget work, out int end,
        out bool ambiguous)
    {
        end = start;
        ambiguous = false;
        if (start >= text.Length || (text[start] is not ('[' or ':') && HexNibble(text[start]) < 0)) return false;

        var tokenEnd = ReadUrlTokenEnd(text, start, work);
        if (work.IsExceeded)
        {
            end = text.Length;
            ambiguous = true;
            return true;
        }

        var token = text[start..tokenEnd];
        if (token.Length == 0) return false;
        if (token[0] == '[')
        {
            if (TryReadBracketedIpv6Token(token))
            {
                end = tokenEnd;
                return true;
            }

            if (token.Contains(':'))
            {
                end = tokenEnd;
                ambiguous = true;
                return true;
            }

            return false;
        }

        if (HasLexicallySeparatedIpv4Candidate(token))
        {
            end = tokenEnd;
            ambiguous = true;
            return true;
        }

        var separator = token.IndexOfAny(['/', ':', '?', '#', '\\', '@']);
        var host = separator < 0 ? token : token[..separator];
        if (IsIpv4Host(host))
        {
            end = tokenEnd;
            if (separator < 0 || token[separator] == '/' || IsValidPortAndPath(token[separator..])) return true;
            ambiguous = true;
            return true;
        }

        if (IsScopedIpv4Host(host))
        {
            end = tokenEnd;
            if (separator < 0 || token[separator] == '/' || IsValidPortAndPath(token[separator..])) return true;
            ambiguous = true;
            return true;
        }

        if (separator >= 0 && IsAlternateIpv4Host(host))
        {
            var suffix = token[separator..];
            if (token[separator] == '/'
                || (IsValidPortAndPath(suffix)
                    && (host.Length >= 8 || host.StartsWith('0') || suffix.Contains('/')
                        || !IsOrdinaryNumericTime(host, suffix))))
            {
                end = tokenEnd;
                return true;
            }

            // A short numeric colon pair that forms an ordinary time remains prose.
            if (IsValidPortAndPath(suffix)) return false;
            end = tokenEnd;
            ambiguous = true;
            return true;
        }

        if (token == "::1")
        {
            end = tokenEnd;
            return true;
        }

        var addressEnd = token.IndexOf('/');
        if (addressEnd < 0) addressEnd = token.Length;
        var ipv6Candidate = token[..addressEnd];
        if (ipv6Candidate.Contains("::", StringComparison.Ordinal)
            || (ipv6Candidate.Count(character => character == ':') >= 2
                && TryParseIpv6Literal(ipv6Candidate, out _)))
        {
            end = tokenEnd;
            ambiguous = true;
            return true;
        }

        return false;
    }

    private static bool HasLexicallySeparatedIpv4Candidate(string token)
    {
        for (var index = 0; index < token.Length; index++)
        {
            if (!IsAuthorityLexicalSeparator(token[index])) continue;
            var host = token.AsSpan(0, index);
            if (IsDnsDotSeparator(token[index])
                && !IsIpv4Host(host)
                && !IsScopedIpv4Host(host)
                && !(IsAlternateIpv4Host(host) && (host.Length >= 8 || host.StartsWith('0'))))
                continue;
            if (IsIpv4Host(host) || IsScopedIpv4Host(host) || IsAlternateIpv4Host(host)) return true;
        }

        return false;
    }

    private static bool IsAuthorityLexicalSeparator(char character) =>
        character is '|' or '&' or ',' or ';' or '!' or '='
            or '｜' or '＆' or '，' or '；' or '！' or '＝'
            || (character > 127
                && CharUnicodeInfo.GetUnicodeCategory(character) is UnicodeCategory.ConnectorPunctuation
                    or UnicodeCategory.DashPunctuation or UnicodeCategory.OpenPunctuation
                    or UnicodeCategory.ClosePunctuation or UnicodeCategory.InitialQuotePunctuation
                    or UnicodeCategory.FinalQuotePunctuation or UnicodeCategory.OtherPunctuation);

    private static bool ContainsAuthorityLexicalSeparator(string authority)
    {
        foreach (var character in authority)
        {
            if (IsAuthorityLexicalSeparator(character)) return true;
        }

        return false;
    }

    private static bool IsIpv4Host(string host) => IsIpv4Host(host.AsSpan());

    private static bool IsIpv4Host(ReadOnlySpan<char> host)
    {
        var labelCount = 0;
        var labelStart = 0;
        for (var index = 0; index <= host.Length; index++)
        {
            if (index < host.Length && host[index] != '.') continue;
            var labelLength = index - labelStart;
            if (labelLength is 0 or > 3) return false;
            var label = host.Slice(labelStart, labelLength);
            foreach (var character in label)
            {
                if (!char.IsAsciiDigit(character)) return false;
            }

            if (!int.TryParse(label, NumberStyles.None, CultureInfo.InvariantCulture, out var value) || value > 255)
                return false;
            labelCount++;
            labelStart = index + 1;
        }

        return labelCount == 4;
    }

    private static bool IsScopedIpv4Host(string host) => IsScopedIpv4Host(host.AsSpan());

    private static bool IsScopedIpv4Host(ReadOnlySpan<char> host)
    {
        var scopeSeparator = host.IndexOf('%');
        if (scopeSeparator <= 0 || scopeSeparator == host.Length - 1) return false;

        var address = host[..scopeSeparator];
        if (!address.Contains('.') || !IPAddress.TryParse(address, out var parsed)
            || parsed.AddressFamily != AddressFamily.InterNetwork)
            return false;

        var scope = host[(scopeSeparator + 1)..];
        if (scope.StartsWith("25", StringComparison.Ordinal)) scope = scope[2..];
        if (scope.Length == 0) return false;
        foreach (var character in scope)
        {
            if (IsAsciiLetter(character) || char.IsAsciiDigit(character) || character is '_' or '-' or '.')
                continue;
            return false;
        }

        return true;
    }

    private static bool IsAlternateIpv4Host(string host) => IsAlternateIpv4Host(host.AsSpan());

    private static bool IsAlternateIpv4Host(ReadOnlySpan<char> host)
    {
        if (host.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            var digits = host[2..];
            if (digits.Length is 0 or > 8) return false;
            foreach (var character in digits)
            {
                if (HexNibble(character) < 0) return false;
            }

            return true;
        }

        // Bare decimal values remain ordinary prose unless an authority, port, or path
        // supplies the missing context. Short decimal/octal forms are valid Uri hosts.
        if (host.Length is < 1 or > 10) return false;
        foreach (var character in host)
        {
            if (!char.IsAsciiDigit(character)) return false;
        }

        return uint.TryParse(host, NumberStyles.None, CultureInfo.InvariantCulture, out _);
    }

    private static bool IsOrdinaryNumericTime(string host, string suffix)
    {
        if (!int.TryParse(host, NumberStyles.None, CultureInfo.InvariantCulture, out var hour) || hour > 23)
            return false;
        if (!int.TryParse(suffix.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var minute)
            || minute > 59)
            return false;

        return true;
    }

    private static bool TryReadBracketedIpv6Token(string token)
    {
        var close = token.IndexOf(']');
        if (close <= 1 || !TryParseIpv6Literal(token[1..close], out _)) return false;
        return IsValidIpSuffix(token[(close + 1)..]);
    }

    private static bool TryParseIpv6Literal(string literal, out IPAddress? address)
    {
        address = null;
        var scopeSeparator = literal.IndexOf('%');
        if (scopeSeparator >= 0)
        {
            if (scopeSeparator == literal.Length - 1) return false;
            literal = literal[..scopeSeparator];
        }

        if (!IPAddress.TryParse(literal, out var parsed) || parsed.AddressFamily != AddressFamily.InterNetworkV6)
            return false;
        address = parsed;
        return true;
    }

    private static bool IsValidIpSuffix(string suffix)
    {
        if (suffix.Length == 0 || suffix[0] == '/') return true;
        return IsValidPortAndPath(suffix);
    }

    private static bool IsValidPortAndPath(string suffix)
    {
        if (suffix.Length == 0 || suffix[0] != ':') return false;
        var index = 1;
        while (index < suffix.Length && char.IsAsciiDigit(suffix[index])) index++;
        return index > 1 && (index == suffix.Length || suffix[index] == '/');
    }

    private static bool TryReadBareAuthority(string text, int start, SanitizationWorkBudget work, out int end,
        out bool ambiguous)
    {
        end = start;
        ambiguous = false;
        if (TryReadCompleteBareAuthority(text, start, work, out end, out ambiguous)) return true;
        if (!HasBareAuthorityPrefix(text, start, work))
        {
            if (work.IsExceeded)
            {
                end = text.Length;
                ambiguous = true;
                return true;
            }

            return false;
        }

        var tokenEnd = ReadUrlTokenEnd(text, start, work);
        if (work.IsExceeded)
        {
            end = text.Length;
            ambiguous = true;
            return true;
        }

        if (tokenEnd <= start) return false;
        var token = text[start..tokenEnd];
        if (tokenEnd < text.Length && text[tokenEnd] == ':'
            && IsStructuredOnlyAuthorityCandidate(token, work))
        {
            end = tokenEnd;
            ambiguous = true;
            return true;
        }

        var backslash = token.IndexOf('\\');
        if (backslash >= 0 && (token.Contains('/') || token.Contains(':') || token.Contains('@')
            || (backslash > 0 && LooksLikeHost(token[..backslash], work))))
        {
            end = tokenEnd;
            ambiguous = true;
            return true;
        }

        var at = token.IndexOfAny(EmailAtSeparators);
        if (at >= 0 && !IsEmailLikeUserinfoToken(token, work))
        {
            end = tokenEnd;
            ambiguous = true;
            return true;
        }

        if (!TrySplitBareAuthority(token, out var host, out var hasPortOrPath))
        {
            var colon = token.IndexOf(':');
            if (colon > 0 && (IsCompleteBareDnsHost(token[..colon], allowNumericFinalLabelProse: false, work)
                              || token[..colon].Equals("localhost", StringComparison.OrdinalIgnoreCase)))
            {
                end = tokenEnd;
                ambiguous = true;
                return true;
            }

            return false;
        }

        if (!hasPortOrPath || !LooksLikeHost(host, work)) return false;

        end = tokenEnd;
        if (IsCompleteBareAuthorityCandidate(host, allowNumericFinalLabelProse: false, work)) return true;
        if (Uri.TryCreate("http://" + NormalizeDnsDotSeparators(token), UriKind.Absolute, out var uri)
            && !string.IsNullOrEmpty(uri.Host))
        {
            return true;
        }

        ambiguous = true;
        return true;
    }

    private static bool TryReadCompleteBareAuthority(string text, int start, SanitizationWorkBudget work,
        out int end, out bool ambiguous)
    {
        end = start;
        ambiguous = false;
        if (start >= text.Length || !char.IsLetterOrDigit(text[start])) return false;

        var tokenEnd = start;
        var scanEnd = Math.Min(text.Length, start + 253);
        var firstAlternateDot = -1;
        var hasDnsDotSeparator = false;
        while (tokenEnd < scanEnd
               && (IsDnsHostCharacter(text[tokenEnd]) || IsDnsDotSeparator(text[tokenEnd])))
        {
            hasDnsDotSeparator |= IsDnsDotSeparator(text[tokenEnd]);
            if (firstAlternateDot < 0 && IsAlternateDnsDotSeparator(text[tokenEnd]))
                firstAlternateDot = tokenEnd;
            tokenEnd++;
        }

        if (scanEnd < text.Length
            && hasDnsDotSeparator
            && (IsDnsHostCharacter(text[scanEnd])
                || (IsDnsDotSeparator(text[scanEnd])
                    && scanEnd + 1 < text.Length
                    && IsDnsHostCharacter(text[scanEnd + 1]))))
        {
            end = scanEnd;
            ambiguous = true;
            return true;
        }

        var authorityEnd = tokenEnd;
        while (tokenEnd > start && IsDnsDotSeparator(text[tokenEnd - 1])) tokenEnd--;

        var token = text[start..tokenEnd];
        var hasTrailingRootDot = tokenEnd < authorityEnd;
        var continuationIndex = hasTrailingRootDot ? authorityEnd : tokenEnd;
        var hasStructuredContinuation = continuationIndex < text.Length
            && IsStructuredAuthorityContinuation(text[continuationIndex]);
        if (hasTrailingRootDot && hasStructuredContinuation)
        {
            // A root dot is authority syntax once structured input follows. Validate
            // the original candidate strictly before numeric/version prose exceptions.
            if (authorityEnd - tokenEnd != 1
                || !IsCompleteBareAuthorityCandidate(text[start..authorityEnd],
                    allowNumericFinalLabelProse: false, work))
            {
                end = authorityEnd;
                ambiguous = true;
                return true;
            }
        }
        else if (!IsCompleteBareAuthorityCandidate(token, work: work)
                 && !(hasStructuredContinuation && IsStructuredOnlyAuthorityCandidate(token, work)))
        {
            return false;
        }

        // Keep the established fail-closed treatment of lexical suffixes such as
        // db.internal。private. A root dot or structured continuation instead makes
        // the complete mixed-separator token unambiguous authority syntax.
        if (firstAlternateDot > start
            && !hasTrailingRootDot
            && !hasStructuredContinuation
            && IsCompleteBareAuthorityCandidate(text[start..firstAlternateDot], work: work))
        {
            end = firstAlternateDot;
            ambiguous = true;
            return true;
        }

        if (IsEmailDomainStart(text, start, tokenEnd)) return false;
        if (!work.TryConsume(tokenEnd - start))
        {
            end = text.Length;
            ambiguous = true;
            return true;
        }

        if (hasStructuredContinuation)
        {
            if (text[continuationIndex] is ':' or '/') return false;
            end = tokenEnd;
            ambiguous = true;
            return true;
        }

        if (hasTrailingRootDot
            && authorityEnd - tokenEnd == 1
            && start == 0
            && authorityEnd == text.Length
            && token.Count(IsDnsDotSeparator) >= 2)
        {
            end = authorityEnd;
            return true;
        }

        if (tokenEnd < text.Length)
        {
            var next = text[tokenEnd];
            if (next == '.' || IsAuthorityLexicalSeparator(next))
            {
                if (!IsTerminalAuthorityPunctuation(text, tokenEnd)) ambiguous = true;
                end = tokenEnd;
                return true;
            }

            if (!IsBareAuthorityTerminalBoundary(next)) return false;
        }

        end = tokenEnd;
        return true;
    }

    private static bool IsTerminalAuthorityPunctuation(string text, int index)
    {
        if (index + 1 >= text.Length) return true;
        var next = text[index + 1];
        return char.IsWhiteSpace(next)
            || next is '<' or '>' or '"' or '\'' or '`' or ',' or ';' or ')' or ']' or '}';
    }

    private static bool IsBareAuthorityTerminalBoundary(char character)
    {
        if (char.IsWhiteSpace(character) || character is '<' or '>' or '"' or '`' or '\'') return true;
        if (character is '.' or ',' or ';' or '!' or ')' or ']' or '}' or '|' or '&') return true;
        return character > 127
            && CharUnicodeInfo.GetUnicodeCategory(character) is UnicodeCategory.DashPunctuation
                or UnicodeCategory.OpenPunctuation or UnicodeCategory.ClosePunctuation
                or UnicodeCategory.InitialQuotePunctuation or UnicodeCategory.FinalQuotePunctuation
                or UnicodeCategory.OtherPunctuation;
    }

    private static bool IsStructuredAuthorityContinuation(char character) =>
        character is ':' or '/' or '?' or '#' or '@' or '\\' or '%';

    private static bool IsEmailDomainStart(string text, int start, int end)
    {
        if (start == 0 || text[start - 1] != '@') return false;
        var emailStart = start - 1;
        while (emailStart > 0 && (IsKeyCharacter(text[emailStart - 1]) || text[emailStart - 1] is '+' or '%'))
            emailStart--;
        var email = text[emailStart..end];
        var match = EmailAddress.Match(email);
        return match.Success && match.Index == 0 && match.Length == email.Length;
    }

    private static bool IsCompleteBareAuthorityCandidate(string candidate, bool allowNumericFinalLabelProse = true,
        SanitizationWorkBudget? work = null)
    {
        var normalized = NormalizeDnsAuthorityHost(candidate);
        return normalized.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || IsCompleteBareDnsHost(normalized, allowNumericFinalLabelProse, work);
    }

    private static bool IsStructuredOnlyAuthorityCandidate(string candidate, SanitizationWorkBudget work) =>
        !IsCompleteBareAuthorityCandidate(candidate, work: work)
        && IsCompleteBareAuthorityCandidate(candidate, allowNumericFinalLabelProse: false, work);

    private static string NormalizeDnsAuthorityHost(string host)
    {
        var normalized = NormalizeDnsDotSeparators(host);
        return normalized.Length > 0 && normalized[^1] == '.' ? normalized[..^1] : normalized;
    }

    private static bool IsCompleteBareDnsHost(string host, bool allowNumericFinalLabelProse = true,
        SanitizationWorkBudget? work = null)
    {
        var normalized = NormalizeDnsAuthorityHost(host);
        if (normalized.Length is < 3 or > 253 || normalized.IndexOf('.') < 0) return false;
        if (ContainsNonAscii(normalized))
        {
            if (work is not null && !work.TryConsume(normalized.Length * MaximumIdnMappingWorkFactor))
                return false;
            try
            {
                normalized = Idn.GetAscii(normalized);
            }
            catch (ArgumentException)
            {
                return false;
            }
        }

        return IsCompleteDnsHost(normalized, allowNumericFinalLabelProse);
    }

    private static bool IsDnsDotSeparator(char character) =>
        character is '.' or '。' or '．' or '｡' or '\u2024' or '\uFE52';

    private static bool IsAlternateDnsDotSeparator(char character) =>
        character is '。' or '．' or '｡' or '\u2024' or '\uFE52';

    private static string NormalizeDnsDotSeparators(string value)
    {
        char[]? normalized = null;
        for (var index = 0; index < value.Length; index++)
        {
            if (!IsAlternateDnsDotSeparator(value[index])) continue;
            normalized ??= value.ToCharArray();
            normalized[index] = '.';
        }

        return normalized is null ? value : new string(normalized);
    }

    private static bool IsCompleteDnsHost(string host, bool allowNumericFinalLabelProse)
    {
        if (host.Length is < 3 or > 253 || host.IndexOf('.') < 0) return false;
        var labels = host.Split('.');
        if (labels.Length < 2 || !host.Any(IsAsciiLetter)) return false;
        var finalLabel = labels[^1];
        if (finalLabel.Length == 0
            || (finalLabel.Length == 1 && !char.IsAsciiDigit(finalLabel[0]))) return false;
        // The prose exception applies only to a complete bare token. Structured
        // authorities use the same DNS validation without this exception.
        if (allowNumericFinalLabelProse && IsBareNumericLabelProse(labels)) return false;
        foreach (var label in labels)
        {
            if (label.Length is 0 or > 63 || label[0] == '-' || label[^1] == '-') return false;
            foreach (var character in label)
            {
                if (IsAsciiLetter(character) || char.IsAsciiDigit(character) || character == '-') continue;
                return false;
            }
        }

        return true;
    }

    private static bool IsBareNumericLabelProse(string[] labels) =>
        IsSingleNumericFinalLabelWithoutPrefixDigit(labels)
        || IsBareVersionLabelSequence(labels);

    private static bool IsBareVersionLabelSequence(string[] labels)
    {
        if (labels.Length < 3 || !labels[^1].All(char.IsAsciiDigit)) return false;
        var firstLabel = labels[0];
        var hasVersionPrefix = firstLabel.Length > 1
            && firstLabel[0] is 'v' or 'V'
            && firstLabel[1..].All(char.IsAsciiDigit);
        return (firstLabel.Length > 0 && firstLabel.All(IsAsciiLetter) || hasVersionPrefix)
            && labels.Skip(1).All(label => label.Length > 0 && label.All(char.IsAsciiDigit));
    }

    private static bool IsSingleNumericFinalLabelWithoutPrefixDigit(string[] labels) =>
        labels.Length > 1
        && labels[^1].Length == 1
        && char.IsAsciiDigit(labels[^1][0])
        && !labels[..^1].Any(label => label.Any(char.IsAsciiDigit));

    private static bool HasBareAuthorityPrefix(string text, int start, SanitizationWorkBudget work)
    {
        for (var index = start; index < text.Length; index++)
        {
            if (!work.TryConsume()) return false;
            var character = text[index];
            if (character is '/' or ':' or '\\' || IsAtSeparator(character)) return true;
            if (char.IsWhiteSpace(character) || character is '<' or '>' or '"' or '`')
                return false;
            if (character == '\'' && !IsInlineUserinfoApostrophe(text, index, start)) return false;
        }

        return false;
    }

    private static bool IsEmailLikeUserinfoToken(string token, SanitizationWorkBudget work)
    {
        var at = token.IndexOfAny(EmailAtSeparators);
        if (at <= 0 || at != token.LastIndexOfAny(EmailAtSeparators) || token[at] != '@') return false;
        var userinfo = token[..at];
        var host = token[(at + 1)..];
        var email = EmailAddress.Match(token);
        return userinfo.IndexOfAny([':', '\\', '/', '?', '#']) < 0
            && host.IndexOfAny([':', '\\', '/', '?', '#', '@']) < 0
            && host.Contains('.')
            && Uri.CheckHostName(host) == UriHostNameType.Dns
            && email.Success
            && email.Index == 0
            && email.Length == token.Length
            && !host.Split('.').Any(label => label.StartsWith("xn--", StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsAtSeparator(char character) =>
        character is '@' or '＠' or '﹫';

    private static bool TrySplitBareAuthority(string token, out string host, out bool hasPortOrPath)
    {
        host = string.Empty;
        hasPortOrPath = false;
        if (token.Length == 0) return false;

        if (token[0] == '[')
        {
            var close = token.IndexOf(']');
            if (close <= 1) return false;
            host = token[1..close];
            if (!IPAddress.TryParse(host, out _)) return false;
            var suffix = token[(close + 1)..];
            if (suffix.Length == 0) return false;
            if (suffix[0] == ':')
            {
                var portEnd = 1;
                while (portEnd < suffix.Length && char.IsAsciiDigit(suffix[portEnd])) portEnd++;
                if (portEnd == 1 || (portEnd < suffix.Length && suffix[portEnd] != '/')) return false;
            }
            else if (suffix[0] != '/')
            {
                return false;
            }

            hasPortOrPath = true;
            return true;
        }

        var separator = token.IndexOfAny(['/', ':']);
        if (separator < 0) return false;
        host = token[..separator];
        var remainder = token[separator..];
        if (remainder[0] == ':')
        {
            var portEnd = 1;
            while (portEnd < remainder.Length && char.IsAsciiDigit(remainder[portEnd])) portEnd++;
            if (portEnd == 1) return false;
            if (portEnd < remainder.Length && remainder[portEnd] != '/') return false;
        }

        hasPortOrPath = true;
        return true;
    }

    private static bool LooksLikeHost(string host, SanitizationWorkBudget work)
    {
        host = NormalizeDnsAuthorityHost(host);
        if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase)) return true;
        if (host.Contains('%')) return false;
        if (host.Contains(':')) return IPAddress.TryParse(host, out _);
        if (IPAddress.TryParse(host, out _)) return host.Contains('.');
        return IsCompleteBareDnsHost(host, allowNumericFinalLabelProse: false, work);
    }

    private static int ReadUrlTokenEnd(string text, int start, SanitizationWorkBudget work)
    {
        var end = start;
        while (end < text.Length && !char.IsWhiteSpace(text[end])
               && text[end] is not '<' and not '>' and not '"' and not '`'
               && (text[end] != '\'' || IsInlineUserinfoApostrophe(text, end, start)))
        {
            if (!work.TryConsume())
                return text.Length;
            end++;
        }

        while (end > start && text[end - 1] is '.' or ',' or ';' or ':' or '!' or '?')
            end--;
        TrimUnmatchedUrlClosingDelimiter(text, start, ref end, ')', '(');
        TrimUnmatchedUrlClosingDelimiter(text, start, ref end, ']', '[');
        TrimUnmatchedUrlClosingDelimiter(text, start, ref end, '}', '{');
        TrimUnicodeUrlPunctuation(text, start, ref end);
        return end;
    }

    private static bool IsInlineUserinfoApostrophe(string text, int index, int start) =>
        index > start
        && index + 1 < text.Length
        && IsKeyCharacter(text[index - 1])
        && IsKeyCharacter(text[index + 1]);

    private static void TrimUnmatchedUrlClosingDelimiter(string text, int start, ref int end, char closing,
        char opening)
    {
        if (end <= start || text[end - 1] != closing) return;
        var balance = 0;
        for (var index = start; index < end; index++)
        {
            if (text[index] == opening) balance++;
            else if (text[index] == closing) balance--;
        }

        if (balance < 0) end--;
    }

    private static void TrimUnicodeUrlPunctuation(string text, int start, ref int end)
    {
        while (end > start && (text[end - 1] == '|'
            || (text[end - 1] > 127
                && CharUnicodeInfo.GetUnicodeCategory(text[end - 1]) is UnicodeCategory.DashPunctuation
                    or UnicodeCategory.OpenPunctuation or UnicodeCategory.ClosePunctuation
                    or UnicodeCategory.InitialQuotePunctuation or UnicodeCategory.FinalQuotePunctuation
                    or UnicodeCategory.OtherPunctuation)))
        {
            end--;
        }
    }

    private static bool IsUrlTokenBoundary(string text, int index)
    {
        if (index >= text.Length || char.IsSurrogate(text[index])) return false;
        if (index == 0) return true;

        var previous = text[index - 1];
        if (char.IsSurrogate(previous))
            return char.IsLowSurrogate(previous) && index > 1 && char.IsHighSurrogate(text[index - 2]);

        if (IsAlternateDnsDotSeparator(previous)
            && index > 1
            && IsDnsHostCharacter(text[index - 2])
            && IsDnsHostCharacter(text[index]))
            return false;

        return !IsWordCharacter(previous) && previous is not '.' and not '-' and not '%';
    }

    private static bool IsDnsHostCharacter(char character) =>
        char.IsLetterOrDigit(character) || IsCombiningMark(character) || character == '-';

    private static bool IsAsciiLetter(char character) => character is >= 'A' and <= 'Z' or >= 'a' and <= 'z';

    private static bool IsSchemeCharacter(char character) =>
        IsAsciiLetter(character) || char.IsAsciiDigit(character) || character is '+' or '-' or '.';

    private static bool ContainsSensitivePercentCanonicalization(string text, SanitizationWorkBudget work)
    {
        var candidate = text;
        if (!work.TryConsume(candidate.Length)
            || ContainsNonStandardPercentEscape(candidate)
            || ContainsMalformedEncodedAssignment(candidate, work)
            || ContainsMalformedPercentAuthority(candidate, work))
            return true;
        if (!work.TryConsume(candidate.Length)) return true;
        if (!ContainsValidPercentEscape(candidate)) return false;
        if (candidate.Any(char.IsControl)) return true;

        for (var round = 0; round < MaximumPercentDecodingRounds; round++)
        {
            if (!work.TryConsume(candidate.Length)
                || ContainsUnsafeUnicode(candidate)
                || ContainsAnyDetector(candidate, work))
                return true;
            var result = DecodePercentEncoding(candidate, out var decoded);
            if (result == PercentDecodingResult.Invalid) return true;
            if (result == PercentDecodingResult.Unchanged) return false;

            candidate = decoded;
            if (!work.TryConsume(candidate.Length)
                || ContainsUnsafeUnicode(candidate)
                || ContainsNonStandardPercentEscape(candidate)
                || ContainsMalformedEncodedAssignment(candidate, work)
                || ContainsMalformedPercentAuthority(candidate, work))
                return true;
        }

        // Residual encodings after the bounded budget cannot be proven safe.
        return !work.TryConsume(candidate.Length)
            || ContainsAnyDetector(candidate, work)
            || ContainsNonStandardPercentEscape(candidate)
            || ContainsMalformedEncodedAssignment(candidate, work)
            || ContainsMalformedPercentAuthority(candidate, work)
            || ContainsValidPercentEscape(candidate);
    }

    private enum PercentDecodingResult
    {
        Unchanged,
        Decoded,
        Invalid
    }

    private static PercentDecodingResult DecodePercentEncoding(string text, out string decoded)
    {
        decoded = text;
        if (text.IndexOf('%') < 0) return PercentDecodingResult.Unchanged;

        var output = new StringBuilder(text.Length);
        using var bytes = new MemoryStream(text.Length);
        var changed = false;
        for (var index = 0; index < text.Length;)
        {
            if (!IsValidPercentEscape(text, index))
            {
                output.Append(text[index++]);
                continue;
            }

            changed = true;
            bytes.SetLength(0);
            do
            {
                bytes.WriteByte((byte)((HexNibble(text[index + 1]) << 4) | HexNibble(text[index + 2])));
                index += 3;
            } while (IsValidPercentEscape(text, index));

            try
            {
                output.Append(StrictUtf8.GetString(bytes.GetBuffer(), 0, (int)bytes.Length));
            }
            catch (DecoderFallbackException)
            {
                return PercentDecodingResult.Invalid;
            }
        }

        decoded = output.ToString();
        return changed ? PercentDecodingResult.Decoded : PercentDecodingResult.Unchanged;
    }

    private static bool ContainsValidPercentEscape(string text)
    {
        for (var index = 0; index + 2 < text.Length; index++)
        {
            if (IsValidPercentEscape(text, index)) return true;
        }

        return false;
    }

    private static bool IsFullyPercentEncoded(string text)
    {
        if (text.Length == 0 || text.Length % 3 != 0) return false;
        for (var index = 0; index < text.Length; index += 3)
        {
            if (!IsValidPercentEscape(text, index)) return false;
        }

        return true;
    }

    private static bool IsValidPercentEscape(string text, int index) =>
        index + 2 < text.Length && text[index] == '%'
        && HexNibble(text[index + 1]) >= 0 && HexNibble(text[index + 2]) >= 0;

    private static bool ContainsNonStandardPercentEscape(string text)
    {
        for (var index = 0; index + 1 < text.Length; index++)
        {
            if (text[index] != '%') continue;
            var marker = text[index + 1];
            if (marker is 'u' or 'U')
            {
                var digitStart = index + 2;
                if (digitStart < text.Length && text[digitStart] == '{')
                {
                    var end = digitStart + 1;
                    while (end < text.Length && Uri.IsHexDigit(text[end])) end++;
                    if (end > digitStart + 1 && end < text.Length && text[end] == '}') return true;
                }

                var requiredDigits = marker == 'u' ? 4 : 8;
                if (CountHexDigits(text, digitStart, requiredDigits) == requiredDigits) return true;
            }

            if (marker is 'x' or 'X' && CountHexDigits(text, index + 2, 2) == 2) return true;
        }

        return false;
    }

    private static int CountHexDigits(string text, int start, int maximum)
    {
        var count = 0;
        while (count < maximum && start + count < text.Length && Uri.IsHexDigit(text[start + count])) count++;
        return count;
    }

    private static int HexNibble(char character) => character switch
    {
        >= '0' and <= '9' => character - '0',
        >= 'a' and <= 'f' => character - 'a' + 10,
        >= 'A' and <= 'F' => character - 'A' + 10,
        _ => -1
    };

    private static bool ContainsMalformedEncodedAssignment(string text, SanitizationWorkBudget work)
    {
        for (var index = 0; index < text.Length; index++)
        {
            if (!work.TryConsume()) return true;
            if (text[index] == '%' && !IsValidPercentEscape(text, index)
                && (HasSensitiveKeyBeforePercent(text, index, work)
                    || HasMalformedPercentKeyShape(text, index, work)))
                return true;
        }

        return false;
    }

    private static bool HasMalformedPercentKeyShape(string text, int percentIndex, SanitizationWorkBudget work)
    {
        var prefixStart = percentIndex;
        while (prefixStart > 0
               && percentIndex - prefixStart < MaximumWhitespaceSplitKeyCharacters
               && IsKeyCharacter(text[prefixStart - 1]))
        {
            if (!work.TryConsume()) return true;
            prefixStart--;
        }

        var prefix = text[prefixStart..percentIndex];
        if (IsValidScopedIpv4Percent(text, prefixStart, percentIndex, work)) return false;
        var suffixCharacters = new List<char>();
        var observedJunk = false;
        var candidateCharacters = 0;
        var index = percentIndex;
        while (index < text.Length)
        {
            if (!work.TryConsume()) return true;
            if (IsAssignmentSeparator(text[index]))
            {
                if (!observedJunk) return suffixCharacters.Count > 0 || prefix.Length > 0;
                return ReconstructsSensitiveMalformedPercentKey(prefix, suffixCharacters, work);
            }

            if (++candidateCharacters > MaximumWhitespaceSplitKeyCharacters) return true;

            if (StartsBearerCommentSyntax(text, index))
            {
                observedJunk = true;
                if (IsBearerBlockCommentStart(text, index))
                {
                    if (!TrySkipBearerComment(text, ref index, work)) return true;
                }
                else if (!HasLineTerminatorBeforeAssignmentSeparator(text,
                             index + (IsBearerLineCommentStart(text, index) ? 2 : 1), work))
                {
                    index++;
                    continue;
                }
                else if (!TrySkipBearerComment(text, ref index, work))
                {
                    return true;
                }

                while (index < text.Length && IsLineTerminator(text[index]))
                {
                    if (!work.TryConsume()) return true;
                    index++;
                }

                continue;
            }

            if (char.IsWhiteSpace(text[index]) || IsMalformedPercentKeyJunkSeparator(text[index]))
            {
                observedJunk = true;
                index++;
                continue;
            }

            if (IsKeyCharacter(text[index]) || text[index] is '%' or '＿' or '－' or '．')
            {
                if (IsKeyCharacter(text[index])) suffixCharacters.Add(text[index]);
                index++;
                continue;
            }

            return false;
        }

        return false;
    }

    private static bool IsMalformedPercentKeyJunkSeparator(char character) =>
        character is not ('%' or '＿' or '－' or '．') && !char.IsLetterOrDigit(character);

    private static bool IsValidScopedIpv4Percent(string text, int hostStart, int percentIndex,
        SanitizationWorkBudget work)
    {
        if (!IsIpv4Host(text[hostStart..percentIndex])) return false;
        var hostEnd = percentIndex + 1;
        while (hostEnd < text.Length
               && hostEnd - percentIndex <= MaximumWhitespaceSplitKeyCharacters
               && (IsAsciiLetter(text[hostEnd]) || char.IsAsciiDigit(text[hostEnd])
                   || text[hostEnd] is '_' or '-' or '.'))
        {
            if (!work.TryConsume()) return false;
            hostEnd++;
        }

        return (hostEnd >= text.Length || text[hostEnd] is ':' or '/' or '?' or '#')
            && IsScopedIpv4Host(text[hostStart..hostEnd]);
    }

    private static bool HasLineTerminatorBeforeAssignmentSeparator(string text, int start,
        SanitizationWorkBudget work)
    {
        var end = Math.Min(text.Length, start + MaximumWhitespaceSplitKeyCharacters);
        for (var index = start; index < end; index++)
        {
            if (!work.TryConsume()) return true;
            if (IsLineTerminator(text[index])) return true;
            if (IsAssignmentSeparator(text[index])) return false;
        }

        return false;
    }

    private static bool ReconstructsSensitiveMalformedPercentKey(string prefix, List<char> suffixCharacters,
        SanitizationWorkBudget work)
    {
        if (suffixCharacters.Count == 0) return IsSensitiveKey(prefix, work);

        var candidate = new StringBuilder(prefix.Length + suffixCharacters.Count);
        for (var start = 0; start < suffixCharacters.Count; start++)
        {
            if (!work.TryConsume()) return true;
            candidate.Clear();
            candidate.Append(prefix);
            for (var index = start; index < suffixCharacters.Count; index++)
                candidate.Append(suffixCharacters[index]);
            var candidateText = candidate.ToString();
            if ((ContainsNonAscii(candidateText) && IsAmbiguousUnicodeKey(candidateText, work))
                || IsSensitiveKey(candidateText, work))
                return true;
        }

        return false;
    }

    private static bool HasSensitiveKeyBeforePercent(string text, int percentIndex,
        SanitizationWorkBudget work)
    {
        var windowStart = Math.Max(0, percentIndex - MaximumWhitespaceSplitKeyCharacters);
        for (var start = windowStart; start < percentIndex; start++)
        {
            if (!work.TryConsume()) return true;
            if (!TryReadKey(text, start, work, out var key, out var afterKey, out _)
                || !IsSensitiveKey(key, work)
                || !HasOnlyAssignmentGap(text, afterKey, percentIndex, work)) continue;
            return true;
        }

        return false;
    }

    private static bool HasOnlyAssignmentGap(string text, int start, int end, SanitizationWorkBudget work)
    {
        while (start < end)
        {
            if (!work.TryConsume()) return false;
            if (char.IsWhiteSpace(text[start]))
            {
                start++;
                continue;
            }

            if (TrySkipCommentSyntax(text, start, work, out var afterComment) && afterComment <= end)
            {
                start = afterComment;
                continue;
            }

            return false;
        }

        return true;
    }

    private static bool ContainsMalformedPercentAuthority(string text, SanitizationWorkBudget work)
    {
        // Fully encoded tokens have no lexical authority until a decoding round.
        // Check the decoded form instead of rescanning the whole token per %25.
        if (IsFullyPercentEncoded(text)) return false;
        for (var index = 0; index < text.Length; index++)
        {
            if (!work.TryConsume()) return true;
            if (text[index] != '%') continue;
            if (IsValidPercentEscape(text, index)
                && !text.AsSpan(index, 3).Equals("%25", StringComparison.OrdinalIgnoreCase))
                continue;
            if (IsMalformedPercentAuthorityAt(text, index, work)) return true;
        }

        return false;
    }

    private static bool IsMalformedPercentAuthorityAt(string text, int percentIndex, SanitizationWorkBudget work)
    {
        var tokenStart = percentIndex;
        while (tokenStart > 0 && !char.IsWhiteSpace(text[tokenStart - 1])
               && text[tokenStart - 1] is not ('<' or '>' or '"' or '`'))
        {
            if (!work.TryConsume()) return true;
            tokenStart--;
        }

        var tokenEnd = percentIndex + 1;
        while (tokenEnd < text.Length && !char.IsWhiteSpace(text[tokenEnd])
               && text[tokenEnd] is not ('<' or '>' or '"' or '`'))
        {
            if (!work.TryConsume()) return true;
            tokenEnd++;
        }

        var token = text[tokenStart..tokenEnd];
        if (!TryGetAuthorityStart(token, out var authorityStart)) return false;
        var authorityEnd = token.IndexOfAny(['/', '?', '#'], authorityStart);
        if (authorityEnd < 0) authorityEnd = token.Length;
        var authority = token[authorityStart..authorityEnd];
        var at = authority.LastIndexOf('@');
        var hostPortStart = tokenStart + authorityStart + at + 1;
        if (hostPortStart >= tokenStart + authorityEnd) return false;

        var bracketed = text[hostPortStart] == '[';
        var hostStart = bracketed ? hostPortStart + 1 : hostPortStart;
        var hostEnd = tokenStart + authorityEnd;
        if (bracketed)
        {
            var close = text.IndexOf(']', hostStart, hostEnd - hostStart);
            if (close < 0) return false;
            hostEnd = close;
        }
        else
        {
            var port = text.AsSpan(hostStart, hostEnd - hostStart).IndexOf(':');
            if (port >= 0) hostEnd = hostStart + port;
        }

        if (hostStart >= hostEnd) return false;
        var host = text[hostStart..hostEnd];
        var percentInAuthority = percentIndex < tokenStart + authorityEnd;
        var hostCandidate = percentInAuthority && percentIndex >= hostStart && percentIndex < hostEnd
            ? text[hostStart..percentIndex]
            : host;
        if (!IsAuthorityCandidateHost(hostCandidate, work)) return false;

        var hasPath = token.IndexOf('/') >= 0;
        if (!hasPath && !IsContextBareAuthority(hostCandidate, work)) return false;
        if (percentInAuthority && bracketed) return false;
        if (percentInAuthority && IsIpv4Host(hostCandidate))
        {
            // Only a valid scope is proven safe by the subsequent URL pass. Empty,
            // encoded-empty and invalid scopes must fail closed before that pass.
            return !IsScopedIpv4Host(host);
        }

        if (!IsValidPercentEscape(text, percentIndex)) return true;

        // %25 in a non-dotted scope decodes to a malformed percent escape. Valid
        // dotted scoped IPv4 and bracketed IPv6 are removed by the URL pass above.
        return percentInAuthority
            && text.AsSpan(percentIndex, 3).Equals("%25", StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryGetAuthorityStart(string token, out int authorityStart)
    {
        authorityStart = 0;
        if (token.StartsWith("//", StringComparison.Ordinal))
        {
            authorityStart = 2;
            return true;
        }

        var colon = token.IndexOf(':');
        if (colon <= 0 || colon + 2 >= token.Length || token[colon + 1] != '/' || token[colon + 2] != '/')
            return true;
        if (!IsAsciiLetter(token[0])) return false;
        for (var index = 1; index < colon; index++)
        {
            if (!IsSchemeCharacter(token[index])) return false;
        }

        authorityStart = colon + 3;
        return true;
    }

    private static bool IsAuthorityCandidateHost(string host, SanitizationWorkBudget work)
    {
        if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || IsCompleteBareDnsHost(host, allowNumericFinalLabelProse: false, work)
            || IsIpv4Host(host)
            || IsAlternateIpv4Host(host))
            return true;

        var scope = host.IndexOf('%');
        var addressText = scope >= 0 ? host[..scope] : host;
        return IPAddress.TryParse(addressText, out var address)
            && address.AddressFamily == AddressFamily.InterNetworkV6;
    }

    private static bool IsContextBareAuthority(string host, SanitizationWorkBudget work) =>
        host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
        || IsCompleteBareDnsHost(host, work: work)
        || IsIpv4Host(host)
        || (IsAlternateIpv4Host(host) && (host.Length >= 8 || host.StartsWith('0')));

    private static string RedactBearerCredentials(string text, SanitizationWorkBudget work,
        out HashSet<int> generatedMarkers)
    {
        generatedMarkers = new HashSet<int>();
        var output = new StringBuilder(text.Length);
        for (var index = 0; index < text.Length;)
        {
            if (!work.TryConsume()) return string.Empty;
            if (TryReadBearerCredential(text, index, work, out var end))
            {
                generatedMarkers.Add(output.Length);
                output.Append("[redacted]");
                index = end;
                continue;
            }

            output.Append(text[index++]);
        }

        return output.ToString();
    }

    private static bool TryReadBearerCredential(string text, int start, SanitizationWorkBudget work, out int end)
    {
        end = start;
        const string bearer = "Bearer";
        if (start > 0 && IsWordCharacter(text[start - 1])) return false;
        if (start + bearer.Length > text.Length
            || !text.AsSpan(start, bearer.Length).Equals(bearer, StringComparison.OrdinalIgnoreCase)) return false;

        var valueStart = start + bearer.Length;
        if (valueStart >= text.Length || !char.IsWhiteSpace(text[valueStart])) return false;
        while (valueStart < text.Length && char.IsWhiteSpace(text[valueStart]))
        {
            if (!work.TryConsume()) return false;
            valueStart++;
        }

        if (valueStart >= text.Length || IsAssignmentSeparator(text[valueStart])) return false;

        // The next sensitive key owns the assignment. Consuming it as a Bearer value
        // would leave its separator and secret behind after this pass.
        if (TryReadSensitiveAssignment(text, valueStart, work, out _)) return false;

        if (IsBearerAssignmentCandidateStart(text, valueStart))
        {
            if (TryReadBearerStructuredCredential(text, valueStart, work, out end))
            {
                if (ContainsEscapedQuoteSyntax(text.AsSpan(valueStart, end - valueStart))) end = text.Length;
                return true;
            }

            end = text.Length;
            return true;
        }

        if (IsBearerQuotedCredentialStart(text[valueStart]))
        {
            end = text[valueStart] is '"' or '\''
                ? ReadQuotedValueEnd(text, valueStart)
                : text.Length;
            return work.TryConsume(end - valueStart);
        }

        end = valueStart;
        while (end < text.Length && !char.IsWhiteSpace(text[end]) && text[end] is not ',' and not ';')
        {
            if (!work.TryConsume()) return false;
            end++;
        }

        if (end > valueStart)
        {
            var candidate = text.AsSpan(valueStart, end - valueStart);
            if (candidate.IndexOf('"') >= 0 || candidate.IndexOf('\'') >= 0 || ContainsEscapedQuoteSyntax(candidate))
                end = text.Length;
        }

        return end > valueStart;
    }

    private static bool IsBearerAssignmentCandidateStart(string text, int start) =>
        start < text.Length
        && (IsBearerStructuralDelimiter(text[start])
            || StartsBearerCommentSyntax(text, start)
            || NormalizeBearerSyntax(text[start]) is ',' or ';');

    private static char NormalizeBearerSyntax(char character)
    {
        if (character <= 127) return character;
        if (character is >= '！' and <= '～') return (char)(character - 0xFEE0);
        return character switch
        {
            '﹐' => ',', '﹔' => ';', '﹕' => ':', '﹙' => '(', '﹚' => ')',
            '﹛' => '{', '﹜' => '}', '﹝' => '[', '﹞' => ']', '﹤' => '<', '﹥' => '>',
            '﹟' => '#', '﹨' => '\\', '﹦' => '=',
            _ => character
        };
    }

    private static bool IsBearerStructuralDelimiter(char character) =>
        NormalizeBearerSyntax(character) is '{' or '}' or '[' or ']' or '(' or ')' or '<' or '>';

    private static bool StartsBearerCommentSyntax(string text, int start) =>
        start < text.Length
        && (NormalizeBearerSyntax(text[start]) == '#'
            || (NormalizeBearerSyntax(text[start]) == '/'
                && start + 1 < text.Length
                && NormalizeBearerSyntax(text[start + 1]) is '*' or '/'));

    private static bool HasNonAsciiBearerCommentSyntax(string text, int start) =>
        start < text.Length
        && (text[start] > 127
            || (text[start] == '/' && start + 1 < text.Length && text[start + 1] > 127));

    private static bool IsBearerBlockCommentStart(string text, int start) =>
        start + 1 < text.Length
        && NormalizeBearerSyntax(text[start]) == '/'
        && NormalizeBearerSyntax(text[start + 1]) == '*';

    private static bool IsBearerLineCommentStart(string text, int start) =>
        start + 1 < text.Length
        && NormalizeBearerSyntax(text[start]) == '/'
        && NormalizeBearerSyntax(text[start + 1]) == '/';

    private static bool TryFindBearerBlockCommentEnd(string text, int start,
        SanitizationWorkBudget work, out int end)
    {
        for (var index = start; index < text.Length; index++)
        {
            if (!work.TryConsume())
            {
                end = text.Length;
                return false;
            }

            if (index + 1 < text.Length
                && NormalizeBearerSyntax(text[index]) == '*'
                && NormalizeBearerSyntax(text[index + 1]) == '/')
            {
                if (!work.TryConsume())
                {
                    end = text.Length;
                    return false;
                }

                end = index + 2;
                return true;
            }
        }

        end = text.Length;
        return false;
    }

    private static bool TryReadBearerStructuredCredential(string text, int start,
        SanitizationWorkBudget work, out int end)
    {
        end = text.Length;
        var index = start;
        var observedConstruct = false;
        while (index < text.Length)
        {
            if (char.IsWhiteSpace(text[index]))
            {
                if (!work.TryConsume()) return false;
                index++;
                continue;
            }

            if (StartsBearerCommentSyntax(text, index))
            {
                observedConstruct = true;
                if (!TrySkipBearerComment(text, ref index, work)) return false;
                continue;
            }

            if (IsBearerOpeningDelimiter(text[index]))
            {
                observedConstruct = true;
                if (!TryReadBalancedBearerConstruct(text, ref index, work)) return false;
                continue;
            }

            break;
        }

        return observedConstruct
            && index < text.Length
            && TryReadBearerFollowingCredential(text, index, work, out end);
    }

    private static bool TrySkipBearerComment(string text, ref int index, SanitizationWorkBudget work)
    {
        if (IsBearerBlockCommentStart(text, index))
            return TryFindBearerBlockCommentEnd(text, index, work, out index);

        index += IsBearerLineCommentStart(text, index) ? 2 : 1;
        while (index < text.Length && !IsLineTerminator(text[index]))
        {
            if (!work.TryConsume()) return false;
            index++;
        }

        return true;
    }

    private static bool TryReadBalancedBearerConstruct(string text, ref int index,
        SanitizationWorkBudget work)
    {
        var closers = new Stack<char>();
        while (index < text.Length)
        {
            if (IsBearerQuotedCredentialStart(text[index]))
            {
                if (text[index] is not ('"' or '\'')
                    || !TryReadQuotedString(text, index, out _, out var quotedEnd)
                    || !work.TryConsume(quotedEnd - index))
                    return false;
                index = quotedEnd;
                continue;
            }

            if (NormalizeBearerSyntax(text[index]) == '\\') return false;
            if (StartsBearerCommentSyntax(text, index))
            {
                if (!TrySkipBearerComment(text, ref index, work)) return false;
                continue;
            }

            var character = NormalizeBearerSyntax(text[index++]);
            if (!work.TryConsume()) return false;
            if (IsBearerOpeningDelimiter(character))
            {
                closers.Push(character switch
                {
                    '{' => '}',
                    '[' => ']',
                    '(' => ')',
                    _ => '>'
                });
                continue;
            }

            if (character is not ('}' or ']' or ')' or '>')) continue;
            if (closers.Count == 0 || closers.Pop() != character) return false;
            if (closers.Count == 0) return true;
        }

        return false;
    }

    private static bool IsBearerOpeningDelimiter(char character) =>
        NormalizeBearerSyntax(character) is '{' or '[' or '(' or '<';

    private static bool IsBearerQuotedCredentialStart(char character) =>
        NormalizeBearerSyntax(character) is '"' or '\'' or '\\';

    private static bool TryReadBearerFollowingCredential(string text, int start,
        SanitizationWorkBudget work, out int end)
    {
        end = start;
        if (IsBearerQuotedCredentialStart(text[start]))
        {
            end = text[start] is '"' or '\''
                ? ReadQuotedValueEnd(text, start)
                : text.Length;
            return work.TryConsume(end - start);
        }

        while (end < text.Length
               && !char.IsWhiteSpace(text[end])
               && text[end] is not (',' or ';' or ')' or ']' or '}' or '>'))
        {
            if (!work.TryConsume()) return false;
            end++;
        }

        if (end == start) return false;
        var candidate = text.AsSpan(start, end - start);
        if (candidate.IndexOf('"') >= 0 || candidate.IndexOf('\'') >= 0 || ContainsEscapedQuoteSyntax(candidate))
        {
            end = text.Length;
            return true;
        }

        var boundary = end;
        while (boundary < text.Length && char.IsWhiteSpace(text[boundary])) boundary++;
        return boundary >= text.Length || text[boundary] is ',' or ';' or ')' or ']' or '}' or '>';
    }

    private static string RedactSensitiveAssignments(string text, SanitizationWorkBudget work,
        HashSet<int> generatedMarkers)
    {
        var output = new StringBuilder(text.Length);
        for (var index = 0; index < text.Length;)
        {
            if (!work.TryConsume()) return string.Empty;
            if (TryReadSensitiveAssignment(text, index, work, out var end, generatedMarkers))
            {
                output.Append("[redacted]");
                index = end;
                continue;
            }

            output.Append(text[index++]);
        }

        return output.ToString();
    }

    private static bool TryReadSensitiveAssignment(string text, int start, SanitizationWorkBudget work, out int end,
        HashSet<int>? generatedMarkers = null, bool allowCompleteRedactionMarker = false)
    {
        end = start;
        if (!TryReadKey(text, start, work, out var key, out var afterKey, out var malformedKey))
        {
            if (text[start] is '"' or '\'' && TryReadUnclosedQuotedKeyAssignment(text, start, work))
            {
                end = text.Length;
                return true;
            }

            return false;
        }

        if (malformedKey)
        {
            if (key.IndexOfAny([':', '=', '：', '＝']) >= 0
                || TryFindAssignmentSeparator(text, afterKey, work, out _)
                || (IsSensitiveKey(key, work) && HasAssignmentSeparatorInClosedBlockComments(text, afterKey, work)))
            {
                end = text.Length;
                return true;
            }

            return false;
        }

        if (!IsSensitiveKey(key, work))
            return TryReadSplitSensitiveAssignment(text, start, work, out end);
        if (HasUnterminatedCommentAfterKey(text, afterKey, work))
        {
            end = text.Length;
            return true;
        }

        if (!TryFindAssignmentSeparator(text, afterKey, work, out var separator))
        {
            if (HasAssignmentSeparatorInClosedBlockComments(text, afterKey, work))
            {
                end = text.Length;
                return true;
            }

            return false;
        }

        if (HasMalformedAssignmentCandidate(text, start, afterKey, separator))
        {
            end = text.Length;
            return true;
        }

        var valueStart = separator + 1;
        while (valueStart < text.Length && char.IsWhiteSpace(text[valueStart])) valueStart++;
        if (valueStart >= text.Length)
        {
            end = text.Length;
            return true;
        }

        // Only a marker produced by the Bearer pass and forming the complete value
        // is safe to keep. Literal marker-shaped input must not hide a secret suffix.
        if (text.AsSpan(valueStart).StartsWith("[redacted]", StringComparison.Ordinal))
        {
            if (IsCompleteGeneratedRedactionMarker(text, valueStart, generatedMarkers,
                    allowCompleteRedactionMarker))
                return false;
            end = text.Length;
            return true;
        }

        if (text[valueStart] is '"' or '\'' or '\\')
        {
            end = ReadQuotedValueEnd(text, valueStart);
            return true;
        }

        // Unquoted values have no reliable lexical boundary in public prose. Redact
        // through end-of-input so whitespace cannot expose a multiword secret suffix.
        end = text[valueStart] is '{' or '['
            ? ReadBalancedValue(text, valueStart, work)
            : text.Length;

        return true;
    }

    private static bool IsCompleteGeneratedRedactionMarker(string text, int start, HashSet<int>? generatedMarkers,
        bool allowCompleteRedactionMarker)
    {
        const string marker = "[redacted]";
        if (!text.AsSpan(start).StartsWith(marker, StringComparison.Ordinal)) return false;
        if (generatedMarkers is not null && !generatedMarkers.Contains(start)) return false;
        if (generatedMarkers is null && !allowCompleteRedactionMarker) return false;

        var next = start + marker.Length;
        while (next < text.Length && char.IsWhiteSpace(text[next])) next++;
        return next >= text.Length || text[next] is ',' or ';' or '}' or ']' or ')';
    }

    private static bool TryReadSplitSensitiveAssignment(string text, int start, SanitizationWorkBudget work,
        out int end)
    {
        end = start;
        if (TryReadWhitespaceSplitSensitiveAssignment(text, start, work, out end)) return true;

        var observedComment = false;
        var separatorAttempts = 0;
        for (var index = start; index < text.Length;)
        {
            if (!work.TryConsume())
            {
                end = text.Length;
                return true;
            }

            if (TrySkipCommentSyntax(text, index, work, out var afterComment))
            {
                if (TryReadCommentSplitAssignment(text, start, index, afterComment, work, out var malformedEnd))
                {
                    end = malformedEnd;
                    return true;
                }

                index = afterComment;
                observedComment = true;
                continue;
            }

            if (char.IsWhiteSpace(text[index]))
            {
                var next = index;
                while (next < text.Length && char.IsWhiteSpace(text[next])) next++;
                if (!observedComment && (next >= text.Length
                    || (!StartsCommentSyntax(text, next) && !IsAssignmentSeparator(text[next]))))
                    return false;
                index = next;
                continue;
            }

            if (!IsAssignmentSeparator(text[index]))
            {
                if (!observedComment && !IsKeyCharacter(text[index])) return false;
                index++;
                continue;
            }

            // Intermediate separators can precede the suffix that rebuilds a sensitive
            // key. Keep scanning within the existing reconstruction budget.
            if (observedComment && ++separatorAttempts > MaximumCommentKeyReconstructionAttempts)
            {
                end = text.Length;
                return true;
            }

            if (!IsSensitiveKey(text[start..index], work))
            {
                if (!observedComment) return false;
                index++;
                continue;
            }

            end = text.Length;
            return true;
        }

        end = start;
        return false;
    }

    private static bool TryReadWhitespaceSplitSensitiveAssignment(string text, int start,
        SanitizationWorkBudget work, out int end)
    {
        end = start;
        if (start >= text.Length || !IsKeyCharacter(text[start])) return false;

        var index = start;
        var wordCount = 0;
        var keyCharacters = 0;
        while (index < text.Length)
        {
            var wordStart = index;
            while (index < text.Length && IsKeyCharacter(text[index]))
            {
                if (!work.TryConsume() || ++keyCharacters > MaximumWhitespaceSplitKeyCharacters) return false;
                index++;
            }

            if (index == wordStart) return false;
            wordCount++;
            var wordEnd = index;
            while (index < text.Length && char.IsWhiteSpace(text[index])) index++;
            if (index >= text.Length) return false;

            var keyText = text[start..wordEnd];
            var sensitiveKey = wordCount < MaximumWhitespaceSplitKeyWords
                ? IsSensitiveKey(keyText, work)
                : IsThreeWordCredentialKey(keyText);
            if (StartsCommentSyntax(text, index))
            {
                if (!sensitiveKey) return false;
                if (!TrySkipWhitespaceSplitKeyComments(text, work, ref index, out var commentContainsSeparator)
                    || commentContainsSeparator)
                {
                    end = text.Length;
                    return true;
                }

                if (index >= text.Length || !IsAssignmentSeparator(text[index])) return false;
                end = text.Length;
                return true;
            }

            if (IsAssignmentSeparator(text[index]))
            {
                if (!sensitiveKey) return false;
                end = text.Length;
                return true;
            }

            // Bridge only bounded key-shaped whitespace, not arbitrary prose before ':'.
            if (wordCount >= MaximumWhitespaceSplitKeyWords || !IsKeyCharacter(text[index])) return false;
        }

        return false;
    }

    private static bool TrySkipWhitespaceSplitKeyComments(string text, SanitizationWorkBudget work, ref int index,
        out bool containsAssignmentSeparator)
    {
        containsAssignmentSeparator = false;
        while (true)
        {
            while (index < text.Length && char.IsWhiteSpace(text[index]))
            {
                if (!work.TryConsume()) return false;
                index++;
            }
            if (index >= text.Length || !StartsCommentSyntax(text, index)) return true;

            if (IsBlockCommentStart(text, index))
            {
                var payloadStart = index + 2;
                if (!TryFindBlockCommentEnd(text, index, work, out var afterComment)) return false;
                containsAssignmentSeparator |= ContainsAssignmentSeparator(text, payloadStart, afterComment - 2, work);
                index = afterComment;
                continue;
            }

            if (IsLineCommentStart(text, index))
            {
                var payloadStart = index + 2;
                _ = TrySkipLineComment(text, index, work, out var afterComment);
                containsAssignmentSeparator |= ContainsAssignmentSeparator(text, payloadStart, afterComment, work);
                index = afterComment;
            }
            else
            {
                var payloadStart = index + 1;
                index = SkipToLineTerminator(text, payloadStart, work);
                containsAssignmentSeparator |= ContainsAssignmentSeparator(text, payloadStart, index, work);
            }

            if (index >= text.Length) return false;
        }
    }

    private static bool StartsCommentSyntax(string text, int start) =>
        start < text.Length && (text[start] == '#'
            || IsBlockCommentStart(text, start) || IsLineCommentStart(text, start));

    private static bool HasUnterminatedCommentAfterKey(string text, int start, SanitizationWorkBudget work)
    {
        var index = start;
        while (index < text.Length && char.IsWhiteSpace(text[index]))
        {
            if (!work.TryConsume()) return true;
            index++;
        }

        if (index >= text.Length || !StartsCommentSyntax(text, index)) return false;
        if (IsBlockCommentStart(text, index))
            return !TryFindBlockCommentEnd(text, index, work, out _);

        var payloadStart = index + (IsLineCommentStart(text, index) ? 2 : 1);
        while (payloadStart < text.Length && !IsLineTerminator(text[payloadStart]))
        {
            if (!work.TryConsume()) return true;
            payloadStart++;
        }

        return payloadStart >= text.Length;
    }

    private static bool TryReadKey(string text, int start, SanitizationWorkBudget work, out string key, out int end,
        out bool malformed)
    {
        key = string.Empty;
        end = start;
        malformed = false;
        if (start >= text.Length) return false;

        if (text[start] == '\\')
        {
            if (TryFindAssignmentSeparator(text, start, work, out var separator))
            {
                key = text[start..separator];
                end = separator;
                malformed = true;
                return true;
            }

            return false;
        }

        if (text[start] is '"' or '\'')
        {
            if (TryReadQuotedString(text, start, out key, out end))
            {
                malformed = key.Contains('\\');
                return true;
            }

            if (TryReadMalformedQuotedString(text, start, out key, out end))
            {
                malformed = true;
                return true;
            }

            return false;
        }

        if (!IsKeyCharacter(text[start]) || (start > 0 && IsKeyCharacter(text[start - 1]))) return false;
        var keyEnd = start;
        while (keyEnd < text.Length && IsKeyCharacter(text[keyEnd]))
        {
            if (!work.TryConsume()) return false;
            keyEnd++;
        }

        var escapeCandidate = keyEnd;
        while (escapeCandidate < text.Length && char.IsWhiteSpace(text[escapeCandidate]))
        {
            if (!work.TryConsume()) return false;
            escapeCandidate++;
        }

        if (escapeCandidate < text.Length && text[escapeCandidate] == '\\'
            && TryReadMalformedUnquotedKey(text, start, work, out key, out end))
        {
            malformed = true;
            return true;
        }

        end = keyEnd;
        key = text[start..end];
        return true;
    }

    private static bool TryReadMalformedQuotedString(string text, int start, out string value, out int end)
    {
        value = string.Empty;
        end = start;
        if (start >= text.Length || text[start] is not '"' and not '\'') return false;

        var quote = text[start];
        for (var index = start + 1; index < text.Length; index++)
        {
            if (text[index] == '\\')
            {
                if (index + 1 >= text.Length) return false;
                index++;
                continue;
            }

            if (text[index] != quote) continue;
            value = text[(start + 1)..index];
            end = index + 1;
            return true;
        }

        return false;
    }

    private static bool TryReadMalformedUnquotedKey(string text, int start, SanitizationWorkBudget work,
        out string key, out int end)
    {
        key = string.Empty;
        end = start;
        if (!TryFindAssignmentSeparator(text, start, work, out var separator)) return false;

        key = text[start..separator];
        end = separator;
        return true;
    }

    private static bool TryReadUnclosedQuotedKeyAssignment(string text, int start,
        SanitizationWorkBudget work) => TryFindAssignmentSeparator(text, start + 1, work, out _);

    private static bool TrySkipCommentSyntax(string text, int start, SanitizationWorkBudget work, out int end)
    {
        if (TrySkipBlockComment(text, start, work, out end) || TrySkipLineComment(text, start, work, out end))
            return true;
        if (text[start] != '#') return false;

        end = start + 1;
        while (end < text.Length && !char.IsWhiteSpace(text[end]) && !IsAssignmentSeparator(text[end]))
        {
            if (!work.TryConsume())
            {
                end = text.Length;
                break;
            }

            end++;
        }

        return true;
    }

    private static bool TrySkipBlockComment(string text, int start, SanitizationWorkBudget work, out int end)
    {
        end = start;
        if (!IsBlockCommentStart(text, start)) return false;
        _ = TryFindBlockCommentEnd(text, start, work, out end);
        return true;
    }

    private static bool IsBlockCommentStart(string text, int start) =>
        start + 1 < text.Length && text[start] == '/' && text[start + 1] == '*';

    private static bool IsLineCommentStart(string text, int start) =>
        start + 1 < text.Length && text[start] == '/' && text[start + 1] == '/';

    private static bool TryFindBlockCommentEnd(string text, int start, SanitizationWorkBudget work, out int end)
    {
        end = start;
        if (!IsBlockCommentStart(text, start)) return false;

        var commentEnd = text.IndexOf("*/", start + 2, StringComparison.Ordinal);
        var scannedEnd = commentEnd < 0 ? text.Length : commentEnd + 2;
        if (!work.TryConsume(scannedEnd - start))
        {
            end = text.Length;
            return false;
        }

        end = scannedEnd;
        return commentEnd >= 0;
    }

    private static bool TrySkipLineComment(string text, int start, SanitizationWorkBudget work, out int end)
    {
        end = start;
        if (!IsLineCommentStart(text, start)) return false;
        end = SkipToLineTerminator(text, start + 2, work);
        return true;
    }

    private static int SkipToLineTerminator(string text, int start, SanitizationWorkBudget work)
    {
        while (start < text.Length && !IsLineTerminator(text[start]))
        {
            if (!work.TryConsume()) return text.Length;
            start++;
        }

        return start;
    }

    private static bool IsLineTerminator(char character) =>
        character is '\r' or '\n' or '\u0085' or '\u2028' or '\u2029';

    private static bool TryReadCommentSplitAssignment(string text, int start, int commentStart,
        int afterComment, SanitizationWorkBudget work, out int end)
    {
        end = start;
        if (!StartsCommentSyntax(text, commentStart)) return false;

        // Separators inside the observed comment are payload, not the assignment boundary.
        // Hash comments run to the next line terminator; block and line comments already
        // supply the first position after their comment payload.
        var searchStart = afterComment;
        if (text[commentStart] == '#')
        {
            searchStart = commentStart + 1;
            while (searchStart < text.Length && !IsLineTerminator(text[searchStart])) searchStart++;
        }

        var candidateEnd = text.Length;
        for (var index = searchStart; index < text.Length; index++)
        {
            if (!work.TryConsume()) return true;
            if (TryFindBlockCommentEnd(text, index, work, out var afterNestedComment))
            {
                index = afterNestedComment - 1;
                continue;
            }

            if (!IsAssignmentSeparator(text[index])) continue;
            candidateEnd = index;
            break;
        }

        if (!IsSensitiveKey(text[start..candidateEnd], work)) return false;
        end = text.Length;
        return true;
    }

    private static int SkipBackslashSyntax(string text, int start)
    {
        var index = start;
        while (index < text.Length && text[index] == '\\') index++;
        if (index >= text.Length) return index;

        if (text[index] is 'u' or 'U')
        {
            index++;
            for (var digits = 0; digits < 4 && index < text.Length && char.IsAsciiDigit(text[index]); digits++)
                index++;
            return index;
        }

        if (text[index] is 'x' or 'X')
        {
            var escapeEnd = index + 1;
            index++;
            for (var digits = 0; digits < 2 && index < text.Length && Uri.IsHexDigit(text[index]); digits++)
                index++;
            return index - escapeEnd == 2 ? index : escapeEnd;
        }

        return index + 1;
    }

    private static bool TryFindAssignmentSeparator(string text, int start, SanitizationWorkBudget work,
        out int separator)
    {
        for (var index = start; index < text.Length; index++)
        {
            if (!work.TryConsume()) break;
            if (TryFindBlockCommentEnd(text, index, work, out var afterComment))
            {
                index = afterComment - 1;
                continue;
            }

            // Line and hash markers remain in the candidate so a following separator
            // fails closed instead of being mistaken for a clean assignment.
            if (!IsAssignmentSeparator(text[index])) continue;
            separator = index;
            return true;
        }

        separator = -1;
        return false;
    }

    private static bool HasAssignmentSeparatorInClosedBlockComments(string text, int start,
        SanitizationWorkBudget work)
    {
        for (var index = start; index < text.Length; index++)
        {
            if (!work.TryConsume()) return true;
            if (!TryFindBlockCommentEnd(text, index, work, out var afterComment)) continue;
            if (ContainsAssignmentSeparator(text, index + 2, afterComment - 2, work)) return true;
            index = afterComment - 1;
        }

        return false;
    }

    private static bool HasMalformedAssignmentCandidate(string text, int start, int afterKey, int separator)
    {
        if (text.AsSpan(start, separator - start).IndexOf('\\') >= 0) return true;
        for (var index = afterKey; index < separator; index++)
        {
            if (!char.IsWhiteSpace(text[index])) return true;
        }

        return false;
    }

    private static bool IsAssignmentSeparator(char character) =>
        NormalizeBearerSyntax(character) is ':' or '=';

    private static bool ContainsAssignmentSeparator(string text, int start, int end, SanitizationWorkBudget work)
    {
        for (var index = start; index < end; index++)
        {
            if (!work.TryConsume() || IsAssignmentSeparator(text[index])) return true;
        }

        return false;
    }

    private static string RemoveCommentAndEscapeSyntax(string key, SanitizationWorkBudget work)
    {
        var output = new StringBuilder(key.Length);
        for (var index = 0; index < key.Length;)
        {
            if (!work.TryConsume()) return string.Empty;
            if (TrySkipBlockComment(key, index, work, out var afterComment)
                || TrySkipLineComment(key, index, work, out afterComment))
            {
                index = afterComment;
                continue;
            }

            if (key[index] == '\\')
            {
                index = SkipBackslashSyntax(key, index);
                continue;
            }

            output.Append(key[index++]);
        }

        return output.ToString();
    }

    private static bool IsSensitiveKey(string key, SanitizationWorkBudget work)
    {
        var candidate = RemoveCommentAndEscapeSyntax(key, work);
        if (work.IsExceeded) return true;
        if (IsSensitiveNormalizedKey(candidate) || TryReconstructSensitiveCommentKey(candidate, work)) return true;

        return !string.Equals(candidate, key, StringComparison.Ordinal)
            && TryReconstructSensitiveCommentKey(key, work);
    }

    private static bool TryReconstructSensitiveCommentKey(string key, SanitizationWorkBudget work)
    {
        var attempts = 0;
        for (var index = 0; index < key.Length; index++)
        {
            if (!work.TryConsume()) return true;
            int payloadStart;
            if (key[index] == '#')
            {
                payloadStart = index + 1;
            }
            else if (IsBlockCommentStart(key, index) || IsLineCommentStart(key, index))
            {
                payloadStart = index + 2;
            }
            else
            {
                continue;
            }

            var prefix = key[..index];
            for (var suffixStart = payloadStart; suffixStart <= key.Length; suffixStart++)
            {
                if (!work.TryConsume() || ++attempts > MaximumCommentKeyReconstructionAttempts) return true;
                if (IsSensitiveNormalizedKey(prefix + key[suffixStart..])) return true;
            }
        }

        return false;
    }

    private static bool IsSensitiveNormalizedKey(string key)
    {
        var separated = NormalizeKey(key);
        if (separated.Length == 0) return false;
        if (separated.Split('_').Any(IsSensitiveKeyComponent)) return true;

        var compact = separated.Replace("_", string.Empty);
        return SensitiveCompoundKeyPattern.IsMatch(compact) || SensitiveKeySuffixPattern.IsMatch(compact);
    }

    private static bool IsThreeWordCredentialKey(string key) => NormalizeKey(key) is
        "access_key_id" or "api_key_id" or "consumer_key_id" or "signing_key_id"
        or "encryption_key_id" or "client_key_id" or "private_key_id";

    private static string NormalizeKey(string key)
    {
        var normalized = new StringBuilder(key.Length);
        for (var index = 0; index < key.Length; index++)
        {
            var character = key[index];
            if (!char.IsLetterOrDigit(character))
            {
                if (normalized.Length > 0 && normalized[^1] != '_')
                    normalized.Append('_');
                continue;
            }

            var previous = index > 0 ? key[index - 1] : '\0';
            var next = index + 1 < key.Length ? key[index + 1] : '\0';
            var startsWord = char.IsUpper(character) && index > 0
                && (char.IsLower(previous) || char.IsDigit(previous)
                    || (char.IsUpper(previous) && char.IsLower(next)));
            if (startsWord && normalized.Length > 0 && normalized[^1] != '_')
                normalized.Append('_');
            normalized.Append(char.ToLowerInvariant(character));
        }

        return normalized.ToString().Trim('_');
    }

    private static bool IsSensitiveKeyComponent(string component) =>
        SensitiveKeyComponents.Contains(RemoveNumericSuffix(component));

    private static string RemoveNumericSuffix(string value)
    {
        var end = value.Length;
        while (end > 0 && char.IsAsciiDigit(value[end - 1])) end--;
        return value[..end];
    }

    private static bool TryReadQuotedString(string text, int start, out string value, out int end)
    {
        value = string.Empty;
        end = start;
        if (start >= text.Length || text[start] is not '"' and not '\'') return false;

        var quote = text[start];
        for (var index = start + 1; index < text.Length; index++)
        {
            if (text[index] == '\\')
            {
                if (index + 1 >= text.Length) return false;
                index++;
                continue;
            }

            if (text[index] != quote) continue;
            var literal = text[start..(index + 1)];
            if (quote == '\'' && HasInvalidSingleQuotedEscape(literal)) return false;
            try
            {
                value = quote == '"'
                    ? JsonSerializer.Deserialize<string>(literal) ?? string.Empty
                    : UnescapeSingleQuoted(literal);
            }
            catch (JsonException)
            {
                return false;
            }

            end = index + 1;
            return true;
        }

        return false;
    }

    private static bool HasInvalidSingleQuotedEscape(string literal)
    {
        for (var index = 1; index < literal.Length - 1; index++)
        {
            if (literal[index] != '\\') continue;
            index++;
            if (index >= literal.Length - 1) return true;
            if (literal[index] is not '\'' and not '"' and not '\\' and not '/'
                and not 'b' and not 'f' and not 'n' and not 'r' and not 't') return true;
        }

        return false;
    }

    private static string UnescapeSingleQuoted(string literal)
    {
        var output = new StringBuilder(literal.Length - 2);
        for (var index = 1; index < literal.Length - 1; index++)
        {
            if (literal[index] == '\\' && index + 1 < literal.Length - 1)
                index++;
            output.Append(literal[index]);
        }

        return output.ToString();
    }

    private static int ReadQuotedValueEnd(string text, int start)
    {
        // A backslash-escaped quote is ambiguous in public prose. Even an apparent
        // closing delimiter can precede another secret fragment, so consume to EOF.
        if (text[start] == '\\') return text.Length;
        if (!TryReadQuotedString(text, start, out _, out var quotedEnd)) return text.Length;
        if (ContainsEscapedQuoteSyntax(text.AsSpan(start, quotedEnd - start))) return text.Length;

        // Whitespace alone can introduce more secret text; only a structural delimiter
        // or end-of-input proves the quoted credential has ended.
        return IsClosedValueBoundary(text, quotedEnd) ? quotedEnd : text.Length;
    }

    private static bool IsClosedValueBoundary(string text, int index)
    {
        while (index < text.Length && char.IsWhiteSpace(text[index])) index++;
        return index >= text.Length || text[index] is ',' or ';' or '}' or ']' or ')';
    }

    private static int ReadBalancedValue(string text, int start, SanitizationWorkBudget work)
    {
        var closers = new Stack<char>();
        var index = start;
        while (index < text.Length)
        {
            if (IsBearerQuotedCredentialStart(text[index]))
            {
                if (text[index] is not ('"' or '\'')
                    || !TryReadQuotedString(text, index, out _, out var quotedEnd)
                    || !work.TryConsume(quotedEnd - index))
                    return text.Length;
                index = quotedEnd;
                continue;
            }

            if (StartsBearerCommentSyntax(text, index))
            {
                if (!TrySkipBearerComment(text, ref index, work)) return text.Length;
                continue;
            }

            var character = NormalizeBearerSyntax(text[index++]);
            if (!work.TryConsume()) return text.Length;
            if (IsBearerOpeningDelimiter(character))
            {
                closers.Push(character switch
                {
                    '{' => '}',
                    '[' => ']',
                    _ => '>'
                });
                continue;
            }

            if (character is not ('}' or ']' or ')' or '>')) continue;
            if (closers.Count == 0 || closers.Pop() != character) return text.Length;
            if (closers.Count == 0)
            {
                var valueEnd = index;
                return !ContainsEscapedQuoteSyntax(text.AsSpan(start, valueEnd - start))
                    && IsClosedValueBoundary(text, valueEnd)
                    ? valueEnd
                    : text.Length;
            }
        }

        return text.Length;
    }

    private static bool IsKeyCharacter(char character) =>
        char.IsLetterOrDigit(character) || character is '_' or '-' or '.';

    private static bool IsWordCharacter(char character) => char.IsLetterOrDigit(character) || character == '_';

    private static string RedactCompactJws(string text) =>
        CompactJwsCandidate.Replace(text, match => IsCompactJws(match.Value) ? "[redacted]" : match.Value);

    private static bool IsCompactJws(string value)
    {
        var segments = value.Split('.');
        return segments.Length >= 3 && segments.All(IsBase64UrlSegment)
            && TryDecodeProtectedHeader(segments[0]);
    }

    private static bool HasCompactJwsProtectedHeader(string value)
    {
        var segments = value.Split('.');
        return segments.Length >= 3 && TryDecodeProtectedHeader(segments[0]);
    }

    private static bool IsBase64UrlSegment(string segment)
    {
        if (segment.Length == 0) return true;

        var paddingStart = segment.IndexOf('=');
        var dataLength = paddingStart >= 0 ? paddingStart : segment.Length;
        if (paddingStart >= 0 && segment.AsSpan(dataLength).IndexOfAnyExcept('=') >= 0) return false;

        var paddingLength = segment.Length - dataLength;
        if (paddingLength > 2 || dataLength % 4 == 1) return false;
        if (paddingLength > 0 && segment.Length % 4 != 0) return false;

        foreach (var character in segment.AsSpan(0, dataLength))
        {
            if (character is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9'
                or '-' or '_') continue;
            return false;
        }

        return true;
    }

    private static bool TryDecodeProtectedHeader(string segment)
    {
        var base64 = segment.Replace('-', '+').Replace('_', '/');
        base64 = base64.PadRight((base64.Length + 3) / 4 * 4, '=');
        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(base64);
        }
        catch (FormatException)
        {
            return false;
        }

        try
        {
            var json = new UTF8Encoding(false, true).GetString(bytes);
            using var document = JsonDocument.Parse(json);
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("alg", out var algorithm)
                && algorithm.ValueKind == JsonValueKind.String;
        }
        catch (DecoderFallbackException)
        {
            return false;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool ContainsStructuredSecret(string text, SanitizationWorkBudget work,
        bool allowCompleteRedactionMarker)
    {
        for (var index = 0; index < text.Length; index++)
        {
            if (!work.TryConsume()) return true;
            if (TryReadBearerCredential(text, index, work, out _)
                || TryReadSensitiveAssignment(text, index, work, out _,
                    allowCompleteRedactionMarker: allowCompleteRedactionMarker))
                return true;
        }

        return CompactJwsCandidate.Matches(text).Any(match => HasCompactJwsProtectedHeader(match.Value));
    }

    private sealed class SanitizationWorkBudget
    {
        private int _remaining;

        public SanitizationWorkBudget(int inputLength)
        {
            var maximum = (long)inputLength * MaximumFieldWorkFactor + MaximumFieldWorkOverhead;
            _remaining = (int)Math.Min(maximum, MaximumFieldWorkCharacters);
        }

        public bool IsExceeded { get; private set; }

        public bool TryConsume(int count = 1)
        {
            if (IsExceeded) return false;
            if (count < 0 || count > _remaining)
            {
                IsExceeded = true;
                _remaining = 0;
                return false;
            }

            _remaining -= count;
            return true;
        }
    }

    private static bool ContainsEscapedQuoteSyntax(ReadOnlySpan<char> text)
    {
        for (var index = 0; index + 1 < text.Length; index++)
        {
            if (NormalizeBearerSyntax(text[index]) != '\\') continue;
            var modifier = NormalizeBearerSyntax(text[index + 1]);
            if (modifier is '"' or '\'') return true;
            if (modifier is 'x' or 'X')
            {
                if (index + 4 > text.Length) continue;
                var high = HexNibble(NormalizeBearerSyntax(text[index + 2]));
                var low = HexNibble(NormalizeBearerSyntax(text[index + 3]));
                if (high >= 0 && low >= 0 && ((high << 4) | low) is 0x22 or 0x27 or 0x5C) return true;
                continue;
            }

            if (modifier is not ('u' or 'U')) continue;
            var digitCount = modifier == 'u' ? 4 : 8;
            if (index + 2 + digitCount > text.Length) continue;
            uint value = 0;
            var valid = true;
            for (var digit = 0; digit < digitCount; digit++)
            {
                var nibble = HexNibble(NormalizeBearerSyntax(text[index + 2 + digit]));
                if (nibble < 0)
                {
                    valid = false;
                    break;
                }

                value = (value << 4) | (uint)nibble;
            }

            if (valid && value is 0x0022 or 0x0027 or 0x005C) return true;
        }

        return false;
    }

    private static bool HasResidualEscapeFragment(string text) =>
        text.Contains("\\\"", StringComparison.Ordinal)
        || text.Contains("\\'", StringComparison.Ordinal)
        || text.EndsWith("\\", StringComparison.Ordinal);
}
