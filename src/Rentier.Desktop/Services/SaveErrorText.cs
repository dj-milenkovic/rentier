using Rentier.Application.Common;
using Rentier.Desktop.Resources;

namespace Rentier.Desktop.Services;

internal static class SaveErrorText
{
    /// <summary>The localised text for a refused save; null when the error code has none.</summary>
    public static string? For(Error error, ILocalizationService localization)
    {
        var key = error.Code switch
        {
            ErrorCodes.PROFILE_SAVE_INVALID_CHARACTER_FULL_NAME => nameof(Strings.Save_Error_InvalidCharacter_FullName),
            ErrorCodes.PROFILE_SAVE_INVALID_CHARACTER_ADDRESS => nameof(Strings.Save_Error_InvalidCharacter_Address),
            ErrorCodes.PROFILE_SAVE_INVALID_CHARACTER_PHONE_NUMBER => nameof(Strings.Save_Error_InvalidCharacter_PhoneNumber),
            ErrorCodes.PROFILE_SAVE_INVALID_CHARACTER_EMAIL => nameof(Strings.Save_Error_InvalidCharacter_Email),
            ErrorCodes.IMPORTER_SAVE_INVALID_CHARACTER_PAYMENT_NOTES
                or ErrorCodes.FILING_SAVE_INVALID_CHARACTER_PAYMENT_NOTES => nameof(Strings.Save_Error_InvalidCharacter_PaymentNotes),
            _ => null,
        };
        return key is null ? null : localization[key];
    }
}
