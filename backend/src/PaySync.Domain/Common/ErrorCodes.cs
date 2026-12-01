namespace PaySync.Domain.Common;

public static class ErrorCodes
{
    public const string ValidationFailed = "VALIDATION_FAILED";
    public const string InvalidCursor = "INVALID_CURSOR";
    public const string Unauthenticated = "UNAUTHENTICATED";
    public const string InvalidCredentials = "INVALID_CREDENTIALS";
    public const string EmailNotVerified = "EMAIL_NOT_VERIFIED";
    public const string CustomerPendingApproval = "CUSTOMER_PENDING_APPROVAL";
    public const string CustomerRejected = "CUSTOMER_REJECTED";
    public const string CustomerNotActive = "CUSTOMER_NOT_ACTIVE";
    public const string EmailAlreadyRegistered = "EMAIL_ALREADY_REGISTERED";
    public const string VerificationCodeInvalid = "VERIFICATION_CODE_INVALID";
    public const string PasswordIncorrect = "PASSWORD_INCORRECT";
    public const string PasswordLocked = "PASSWORD_LOCKED";
    public const string PinNotSet = "PIN_NOT_SET";
    public const string PinIncorrect = "PIN_INCORRECT";
    public const string PinLocked = "PIN_LOCKED";
    public const string AccountLimitReached = "ACCOUNT_LIMIT_REACHED";
    public const string AccountPassive = "ACCOUNT_PASSIVE";
    public const string AccountClosed = "ACCOUNT_CLOSED";
    public const string RecipientUnavailable = "RECIPIENT_UNAVAILABLE";
    public const string AuthorizationExpired = "AUTHORIZATION_EXPIRED";
    public const string AuthorizationMismatch = "AUTHORIZATION_MISMATCH";
    public const string IdempotencyKeyRequired = "IDEMPOTENCY_KEY_REQUIRED";
    public const string IdempotencyKeyInvalid = "IDEMPOTENCY_KEY_INVALID";
    public const string IdempotencyKeyReused = "IDEMPOTENCY_KEY_REUSED";
    public const string TransactionInProgress = "TRANSACTION_IN_PROGRESS";
    public const string TransactionLimitExceeded = "TRANSACTION_LIMIT_EXCEEDED";
    public const string InsufficientFunds = "INSUFFICIENT_FUNDS";
    public const string BalanceLimitExceeded = "BALANCE_LIMIT_EXCEEDED";
    public const string ProcessingTimeout = "PROCESSING_TIMEOUT";
    public const string IntegrityCheckFailed = "INTEGRITY_CHECK_FAILED";
    public const string ReportRangeTooLarge = "REPORT_RANGE_TOO_LARGE";
    public const string ConcurrencyConflict = "CONCURRENCY_CONFLICT";
    public const string InvalidStateTransition = "INVALID_STATE_TRANSITION";
    public const string Forbidden = "FORBIDDEN";
    public const string NotFound = "NOT_FOUND";
    public const string RateLimited = "RATE_LIMITED";
    public const string InternalError = "INTERNAL_ERROR";
    public const string TemporarilyUnavailable = "TEMPORARILY_UNAVAILABLE";
}
