namespace FinanceManagerApi.Services;

/// <summary>
/// The currency code stored in <c>Settings</c> under <see cref="SettingKeys.Currency"/>.
///
/// The API never formats money — every amount it stores is a bare number, and the
/// symbol, decimal places and prefix/suffix position are a display concern owned by
/// the client. So the only rule enforced here is that a code is well formed:
/// three ASCII letters, stored upper-case, so <c>bdt</c> and <c>BDT</c> are the
/// same setting.
///
/// There is deliberately no list of recognised codes. The catalogue of symbols
/// lives in the client, which must be free to add a currency without an API
/// release; a code the client does not recognise renders as the code itself,
/// which is honest, where a rejected save would only be annoying.
/// </summary>
public static class CurrencyCodes
{
    /// <summary>
    /// The taka. Used as the displayed currency whenever the setting has never
    /// been written, so a fresh install needs no setup step.
    /// </summary>
    public const string Default = "BDT";

    /// <summary>
    /// Accepts <c>BDT</c>, <c>bdt</c> and <c>"BDT"</c> (quoted, as the client
    /// stores it) and returns the canonical upper-case code.
    /// </summary>
    public static bool TryNormalize(string? value, out string normalized)
    {
        normalized = string.Empty;

        var trimmed = value?.Trim().Trim('"').Trim();
        if (trimmed is null || trimmed.Length != 3)
        {
            return false;
        }

        foreach (var character in trimmed)
        {
            if (character is not ((>= 'A' and <= 'Z') or (>= 'a' and <= 'z')))
            {
                return false;
            }
        }

        normalized = trimmed.ToUpperInvariant();
        return true;
    }
}
