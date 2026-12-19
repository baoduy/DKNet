// <copyright file="InputSafetyDetectors.cs" company="https://drunkcoding.net">
// Copyright (c) https://drunkcoding.net. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// </copyright>

using System.Collections.Frozen;
using System.Text.RegularExpressions;

namespace DKNet.FluentValidation.Extensions;

/// <summary>
///     The checks behind the input-safety rules and the request guard. Every regex check has a fixed time limit and
///     fails closed: a check that cannot finish in time counts as a match.
/// </summary>
internal static class InputSafetyDetectors
{
    /// <summary>The fixed time limit of one regex check (R4).</summary>
    internal static readonly TimeSpan DefaultTimeout = TimeSpan.FromMilliseconds(100);

    /// <summary>
    ///     The officially assigned ISO 3166-1 alpha-2 codes (249), copied from the IANA tz database
    ///     <c>iso3166.tab</c>. Not <c>RegionInfo</c>, whose answer depends on the ICU data of the host.
    /// </summary>
    internal static readonly FrozenSet<string> IsoCountryCodes = FrozenSet.ToFrozenSet(
    [
        "AD", "AE", "AF", "AG", "AI", "AL", "AM", "AO", "AQ", "AR", "AS", "AT", "AU", "AW", "AX",
        "AZ", "BA", "BB", "BD", "BE", "BF", "BG", "BH", "BI", "BJ", "BL", "BM", "BN", "BO", "BQ",
        "BR", "BS", "BT", "BV", "BW", "BY", "BZ", "CA", "CC", "CD", "CF", "CG", "CH", "CI", "CK",
        "CL", "CM", "CN", "CO", "CR", "CU", "CV", "CW", "CX", "CY", "CZ", "DE", "DJ", "DK", "DM",
        "DO", "DZ", "EC", "EE", "EG", "EH", "ER", "ES", "ET", "FI", "FJ", "FK", "FM", "FO", "FR",
        "GA", "GB", "GD", "GE", "GF", "GG", "GH", "GI", "GL", "GM", "GN", "GP", "GQ", "GR", "GS",
        "GT", "GU", "GW", "GY", "HK", "HM", "HN", "HR", "HT", "HU", "ID", "IE", "IL", "IM", "IN",
        "IO", "IQ", "IR", "IS", "IT", "JE", "JM", "JO", "JP", "KE", "KG", "KH", "KI", "KM", "KN",
        "KP", "KR", "KW", "KY", "KZ", "LA", "LB", "LC", "LI", "LK", "LR", "LS", "LT", "LU", "LV",
        "LY", "MA", "MC", "MD", "ME", "MF", "MG", "MH", "MK", "ML", "MM", "MN", "MO", "MP", "MQ",
        "MR", "MS", "MT", "MU", "MV", "MW", "MX", "MY", "MZ", "NA", "NC", "NE", "NF", "NG", "NI",
        "NL", "NO", "NP", "NR", "NU", "NZ", "OM", "PA", "PE", "PF", "PG", "PH", "PK", "PL", "PM",
        "PN", "PR", "PS", "PT", "PW", "PY", "QA", "RE", "RO", "RS", "RU", "RW", "SA", "SB", "SC",
        "SD", "SE", "SG", "SH", "SI", "SJ", "SK", "SL", "SM", "SN", "SO", "SR", "SS", "ST", "SV",
        "SX", "SY", "SZ", "TC", "TD", "TF", "TG", "TH", "TJ", "TK", "TL", "TM", "TN", "TO", "TR",
        "TT", "TV", "TW", "TZ", "UA", "UG", "UM", "US", "UY", "UZ", "VA", "VC", "VE", "VG", "VI",
        "VN", "VU", "WF", "WS", "YE", "YT", "ZA", "ZM", "ZW"
    ], StringComparer.Ordinal);

    /// <summary>The fixed message of each error code. No message holds the checked value (R3).</summary>
    internal static readonly FrozenDictionary<string, string> Messages = new Dictionary<string, string>
    {
        [InputSafetyErrorCodes.ScriptMarkup] = "The value must not contain script markup.",
        [InputSafetyErrorCodes.SqlPattern] = "The value must not contain an SQL-injection pattern.",
        [InputSafetyErrorCodes.UnsafeCharacters] = "The value must not contain control, zero-width or bidi-override characters.",
        [InputSafetyErrorCodes.InvalidIdentifier] = "The value may contain only ASCII letters, digits, '_', '.' and '-'.",
        [InputSafetyErrorCodes.ValueNotAllowed] = "The value is not one of the allowed values.",
        [InputSafetyErrorCodes.InvalidCountryCode] = "The value must be an uppercase ISO 3166-1 alpha-2 country code.",
        [InputSafetyErrorCodes.InvalidPhone] = "The value must be an E.164 phone number: '+' and 2 to 15 digits, not starting with 0.",
        [InputSafetyErrorCodes.TooDeep] = "The request is nested more than 16 levels deep."
    }.ToFrozenDictionary(StringComparer.Ordinal);

    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    // <script, </script, <iframe, <object, <embed, javascript: (browsers drop tab, CR and LF inside a URL scheme)
    // and any tag carrying an on…= event attribute. A quoted attribute value may hold '>' without ending the tag.
    private static readonly string ScriptPattern =
        @"</?script|<iframe|<object|<embed|" + string.Join(@"[\t\r\n]*", "javascript".ToCharArray()) + @"\s*:"
        + @"|<[a-z](?:""[^""]*""|'[^']*'|[^>""'])*?(?<=[\s/""'])on[a-z]+\s*=";

    // Keyword pairs only (a single word never matches), a quote followed by an always-true comparison
    // (both sides equal), or a quote followed by ';' or '--'. SqlStatementPattern below extends this list.
    private const string SqlPattern =
        @"\bunion\s+(?:all\s+)?select\b|\bselect\s*\*\s*from\b|\bdrop\s+(?:table|database)\b|\btruncate\s+table\b"
        + @"|\bdelete\s+from\b|\binsert\s+into\b|'\s*or\s+'?(\w+)'?\s*=\s*'?\1(?!\w)|'\s*(?:;|--)";

    // SELECT … FROM on one line, UPDATE <name> SET, ALTER/CREATE TABLE, MERGE INTO, and EXEC/EXECUTE of an sp_/xp_
    // or dot-qualified name. A <name> is a letter or '_', then word characters, optionally dot-qualified. It runs on
    // the linear-time engine: on the backtracking one, SELECT … FROM rescans the rest of the line from every SELECT.
    private const string SqlStatementPattern =
        @"\bselect\b[^\r\n]*\bfrom\b|\bupdate\s+[\p{L}_]\w*(?:\.[\p{L}_]\w*)*\s+set\b"
        + @"|\b(?:alter|create)\s+table\b|\bmerge\s+into\b|\bexec(?:ute)?\s+(?:[sx]p_|[\p{L}_]\w*\.[\p{L}_])";

    /// <summary>Returns <see langword="true" /> when <paramref name="value" /> holds script markup.</summary>
    internal static bool HasScriptMarkup(string value, TimeSpan timeout) => Matches(value, ScriptPattern, timeout);

    /// <summary>Returns <see langword="true" /> when <paramref name="value" /> holds an SQL-injection pattern.</summary>
    internal static bool HasSqlPattern(string value, TimeSpan timeout) =>
        Matches(value, SqlPattern, timeout)
        || Matches(value, SqlStatementPattern, timeout, RegexOptions.NonBacktracking);

    /// <summary>
    ///     Returns <see langword="true" /> when <paramref name="value" /> holds a control character other than tab,
    ///     line feed and carriage return, a zero-width character, a byte-order mark or a bidi-override character.
    /// </summary>
    internal static bool HasUnsafeCharacter(string value) => value.Any(IsUnsafe);

    /// <summary>Returns <see langword="true" /> when every character is an ASCII letter, digit, '_', '.' or '-'.</summary>
    internal static bool IsIdentifier(string value) =>
        value.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '.' or '-');

    /// <summary>Returns <see langword="true" /> for '+' followed by 2 to 15 ASCII digits, the first not 0.</summary>
    internal static bool IsE164Phone(string value) =>
        value.Length is >= 3 and <= 16
        && value[0] == '+'
        && value[1] != '0'
        && value.Skip(1).All(char.IsAsciiDigit);

    private static bool IsUnsafe(char c) =>
        (char.IsControl(c) && c is not ('\t' or '\n' or '\r'))
        || c is >= '\u200B' and <= '\u200D' // zero-width space, non-joiner, joiner
        || c is '\u2060' or '\uFEFF' // word joiner, byte-order mark (zero-width no-break space)
        || c is >= '\u202A' and <= '\u202E' // bidi embedding and override
        || c is >= '\u2066' and <= '\u2069'; // bidi isolate

    private static bool Matches(string value, string pattern, TimeSpan timeout, RegexOptions engine = RegexOptions.None)
    {
        try
        {
            // The static overload reuses the parsed regex from the framework's regex cache.
            return Regex.IsMatch(value, pattern, Options | engine, timeout);
        }
        catch (RegexMatchTimeoutException)
        {
            return true; // fail closed (R4)
        }
    }
}
