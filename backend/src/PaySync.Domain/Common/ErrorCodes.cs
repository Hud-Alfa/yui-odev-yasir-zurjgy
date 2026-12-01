namespace PaySync.Domain.Common;

/// <summary>Values of the <c>code</c> field in error responses.</summary>
public static class ErrorCodes
{
    public const string ValidationFailed = "VALIDATION_FAILED";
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
    public const string Forbidden = "FORBIDDEN";
    public const string NotFound = "NOT_FOUND";
    public const string RateLimited = "RATE_LIMITED";
    public const string InternalError = "INTERNAL_ERROR";
    public const string TemporarilyUnavailable = "TEMPORARILY_UNAVAILABLE";
}
