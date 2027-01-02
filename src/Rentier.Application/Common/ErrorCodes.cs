namespace Rentier.Application.Common;

/// <summary>
/// Centralized registry of all error code constants used by CQRS handlers.
/// All values follow SCREAMING_SNAKE_CASE and the ENTITY_ACTION_REASON naming convention.
/// Uniqueness is enforced by <c>ErrorCodesTests</c>.
/// </summary>
public static class ErrorCodes
{
    public const string DOMAIN_ERROR = "DOMAIN_ERROR";
    public const string NOT_FOUND = "NOT_FOUND";
    public const string INFRASTRUCTURE_ERROR = "INFRASTRUCTURE_ERROR";

    public const string CREDENTIAL_NOT_FOUND = "CREDENTIAL_NOT_FOUND";
    public const string CREDENTIAL_WRITE_FAILED = "CREDENTIAL_WRITE_FAILED";
    public const string CREDENTIAL_READ_FAILED = "CREDENTIAL_READ_FAILED";
    public const string CREDENTIAL_DELETE_FAILED = "CREDENTIAL_DELETE_FAILED";
    public const string PROVIDER_UNAVAILABLE = "PROVIDER_UNAVAILABLE";
    public const string UNSUPPORTED_PLATFORM = "UNSUPPORTED_PLATFORM";

    public const string FILING_BULK_DELETE_FAILED = "FILING_BULK_DELETE_FAILED";
    public const string FILING_BULK_DELETE_INVALID = "FILING_BULK_DELETE_INVALID";
    public const string FILING_CREATE_DUPLICATE = "FILING_CREATE_DUPLICATE";
    public const string FILING_CORRECTION_DETECTED = "FILING_CORRECTION_DETECTED";

    /// <summary>
    /// Export refused: the named free-text field holds a character XML 1.0 cannot carry; the Filings
    /// page maps each to localised text.
    /// </summary>
    public const string FILING_EXPORT_INVALID_CHARACTER_FULL_NAME = "FILING_EXPORT_INVALID_CHARACTER_FULL_NAME";

    /// <inheritdoc cref="FILING_EXPORT_INVALID_CHARACTER_FULL_NAME"/>
    public const string FILING_EXPORT_INVALID_CHARACTER_ADDRESS = "FILING_EXPORT_INVALID_CHARACTER_ADDRESS";

    /// <inheritdoc cref="FILING_EXPORT_INVALID_CHARACTER_FULL_NAME"/>
    public const string FILING_EXPORT_INVALID_CHARACTER_PHONE_NUMBER = "FILING_EXPORT_INVALID_CHARACTER_PHONE_NUMBER";

    /// <inheritdoc cref="FILING_EXPORT_INVALID_CHARACTER_FULL_NAME"/>
    public const string FILING_EXPORT_INVALID_CHARACTER_EMAIL = "FILING_EXPORT_INVALID_CHARACTER_EMAIL";

    /// <inheritdoc cref="FILING_EXPORT_INVALID_CHARACTER_FULL_NAME"/>
    public const string FILING_EXPORT_INVALID_CHARACTER_PAYMENT_NOTES = "FILING_EXPORT_INVALID_CHARACTER_PAYMENT_NOTES";

    /// <summary>
    /// Save refused: invalid text, or a payment notes edit that is not possible. Nothing was written;
    /// the UI maps each code to localised text.
    /// </summary>
    public const string PROFILE_SAVE_INVALID_CHARACTER_FULL_NAME = "PROFILE_SAVE_INVALID_CHARACTER_FULL_NAME";

    /// <inheritdoc cref="PROFILE_SAVE_INVALID_CHARACTER_FULL_NAME"/>
    public const string PROFILE_SAVE_INVALID_CHARACTER_ADDRESS = "PROFILE_SAVE_INVALID_CHARACTER_ADDRESS";

    /// <inheritdoc cref="PROFILE_SAVE_INVALID_CHARACTER_FULL_NAME"/>
    public const string PROFILE_SAVE_INVALID_CHARACTER_PHONE_NUMBER = "PROFILE_SAVE_INVALID_CHARACTER_PHONE_NUMBER";

    /// <inheritdoc cref="PROFILE_SAVE_INVALID_CHARACTER_FULL_NAME"/>
    public const string PROFILE_SAVE_INVALID_CHARACTER_EMAIL = "PROFILE_SAVE_INVALID_CHARACTER_EMAIL";

    /// <inheritdoc cref="PROFILE_SAVE_INVALID_CHARACTER_FULL_NAME"/>
    public const string IMPORTER_SAVE_INVALID_CHARACTER_PAYMENT_NOTES = "IMPORTER_SAVE_INVALID_CHARACTER_PAYMENT_NOTES";

    /// <inheritdoc cref="PROFILE_SAVE_INVALID_CHARACTER_FULL_NAME"/>
    public const string FILING_SAVE_INVALID_CHARACTER_PAYMENT_NOTES = "FILING_SAVE_INVALID_CHARACTER_PAYMENT_NOTES";

    /// <inheritdoc cref="PROFILE_SAVE_INVALID_CHARACTER_FULL_NAME"/>
    public const string FILING_NOTES_TOO_LONG = "FILING_NOTES_TOO_LONG";

    /// <inheritdoc cref="PROFILE_SAVE_INVALID_CHARACTER_FULL_NAME"/>
    public const string FILING_NOTES_LOCKED = "FILING_NOTES_LOCKED";

    /// <inheritdoc cref="PROFILE_SAVE_INVALID_CHARACTER_FULL_NAME"/>
    public const string FILING_NOTES_STALE = "FILING_NOTES_STALE";

    public const string REPORT_BULK_DELETE_FAILED = "REPORT_BULK_DELETE_FAILED";
    public const string REPORT_BULK_DELETE_INVALID = "REPORT_BULK_DELETE_INVALID";
    public const string REPORT_DELETE_FAILED = "REPORT_DELETE_FAILED";
    public const string REPORT_QUERY_FAILED = "REPORT_QUERY_FAILED";
    public const string REPORT_ATTACHMENT_QUERY_FAILED = "REPORT_ATTACHMENT_QUERY_FAILED";
    public const string REPORT_NOT_FOUND = "REPORT_NOT_FOUND";
    public const string REPORT_ATTACHMENT_MISSING = "REPORT_ATTACHMENT_MISSING";
    public const string REPORT_IMPORT_FAILED = "REPORT_IMPORT_FAILED";
    public const string REPORT_IMPORT_DUPLICATE = "REPORT_IMPORT_DUPLICATE";
    public const string REPORT_IMPORT_INVALID_CSV = "REPORT_IMPORT_INVALID_CSV";
    public const string REPORT_PROCESS_NO_ATTACHMENT = "REPORT_PROCESS_NO_ATTACHMENT";
    public const string REPORT_PROCESS_NO_TAXPAYER = "REPORT_PROCESS_NO_TAXPAYER";
    public const string REPORT_PROCESS_PARSE_FAILED = "REPORT_PROCESS_PARSE_FAILED";
    /// <summary>The statement names an account the importer does not expect. The Reports page maps it to localised text.</summary>
    public const string REPORT_PROCESS_ACCOUNT_MISMATCH = "REPORT_PROCESS_ACCOUNT_MISMATCH";
    /// <summary>The importer expects an account but the statement names none. The Reports page maps it to localised text.</summary>
    public const string REPORT_PROCESS_ACCOUNT_MISSING = "REPORT_PROCESS_ACCOUNT_MISSING";
    /// <summary>Every income row of the statement failed, so it created no filings. The Reports page maps it to localised text.</summary>
    public const string REPORT_PROCESS_NO_INCOME_PROCESSED = "REPORT_PROCESS_NO_INCOME_PROCESSED";

    public const string DASHBOARD_QUERY_FAILED = "DASHBOARD_QUERY_FAILED";

    public const string IMPORTER_NOT_FOUND = "IMPORTER_NOT_FOUND";
    public const string IMPORTER_VALIDATION_INVALID_REGEX = "IMPORTER_VALIDATION_INVALID_REGEX";
    public const string IMPORTER_VALIDATION_INVALID_ACCOUNT_ID = "IMPORTER_VALIDATION_INVALID_ACCOUNT_ID";
    public const string IMPORTER_VALIDATION_TOO_MANY_ACCOUNTS = "IMPORTER_VALIDATION_TOO_MANY_ACCOUNTS";

    public const string INVALID_EXCHANGE_RATE = "INVALID_EXCHANGE_RATE";

    public const string MAILBOX_VALIDATION_FAILED = "MAILBOX_VALIDATION_FAILED";

    public const string HOLIDAY_SAVE_DUPLICATE_DATES = "HOLIDAY_SAVE_DUPLICATE_DATES";
    public const string HOLIDAY_SAVE_INVALID_YEAR_RANGE = "HOLIDAY_SAVE_INVALID_YEAR_RANGE";
    public const string HOLIDAY_FETCH_ALL_FAILED = "HOLIDAY_FETCH_ALL_FAILED";

    /// <summary>The stored holidays changed since the Holidays page loaded them; nothing was saved.</summary>
    public const string HOLIDAY_SAVE_STALE = "HOLIDAY_SAVE_STALE";

    /// <summary>
    /// A year the calculation needs has no imported holidays and the web import failed. Temporary:
    /// a statement import is deferred and retried, a manual entry is refused until it succeeds.
    /// </summary>
    public const string HOLIDAYS_UNAVAILABLE = "HOLIDAYS_UNAVAILABLE";

    public const string PAGINATION_VALIDATION_FAILED = "PAGINATION_VALIDATION_FAILED";

    public const string DATE_REQUIRED = "DATE_REQUIRED";
    public const string GROSS_REQUIRED = "GROSS_REQUIRED";
    public const string TICKER_REQUIRED = "TICKER_REQUIRED";
    public const string NET_EXCEEDS_GROSS = "NET_EXCEEDS_GROSS";
    public const string NET_NEGATIVE = "NET_NEGATIVE";
    public const string DATE_IN_FUTURE = "DATE_IN_FUTURE";
    public const string RATE_NOT_FOUND = "RATE_NOT_FOUND";

    /// <summary>
    /// The exchange-rate source could not be reached or read (temporary). Unlike
    /// <see cref="RATE_NOT_FOUND"/>, the rate may exist; report processing defers and retries.
    /// </summary>
    public const string RATE_SOURCE_UNAVAILABLE = "RATE_SOURCE_UNAVAILABLE";

    // The resolver's retry/fallback decisions key off these, so adapters must use the
    // constants, never literals.

    /// <summary>NBS does not publish this currency; the only case where a broker cross-rate may apply.</summary>
    public const string UNSUPPORTED_CURRENCY = "UNSUPPORTED_CURRENCY";

    /// <summary>
    /// NBS does not publish the currency and the statement has a broker rate for it, but none dated
    /// on the day whose NBS pivot rate applies. A rate from another date is never substituted.
    /// </summary>
    public const string CROSS_RATE_DATE_MISMATCH = "CROSS_RATE_DATE_MISMATCH";

    /// <summary>The NBS web app could not be reached (network/HTTP failure).</summary>
    public const string NBS_HTTP_ERROR = "NBS_HTTP_ERROR";

    /// <summary>
    /// The NBS web app answered with a page that is not a readable rate list for the date, or the
    /// requested rate in it is unreadable.
    /// </summary>
    public const string NBS_SCRAPE_ERROR = "NBS_SCRAPE_ERROR";

    public const string REPORT_PROCESS_DEFERRED = "REPORT_PROCESS_DEFERRED";
    public const string REPORT_PROCESS_ATTEMPTS_EXHAUSTED = "REPORT_PROCESS_ATTEMPTS_EXHAUSTED";

    // The update bar maps these to localized text, so the service must use the constants.

    /// <summary>This copy has no self-updating layout (dev run or a classic package).</summary>
    public const string UPDATE_NOT_INSTALLED = "UPDATE_NOT_INSTALLED";

    /// <summary>Nothing to download (no update found) or nothing downloaded to apply.</summary>
    public const string UPDATE_NO_PENDING = "UPDATE_NO_PENDING";

    public const string UPDATE_DOWNLOAD_FAILED = "UPDATE_DOWNLOAD_FAILED";
    public const string UPDATE_DOWNLOAD_CANCELLED = "UPDATE_DOWNLOAD_CANCELLED";
    public const string UPDATE_APPLY_FAILED = "UPDATE_APPLY_FAILED";
}
