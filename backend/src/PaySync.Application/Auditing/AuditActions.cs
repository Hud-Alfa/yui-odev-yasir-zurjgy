namespace PaySync.Application.Auditing;

public static class AuditActions
{
    public const string AdminCreated = "AdminCreated";
    public const string LoginSucceeded = "LoginSucceeded";
    public const string LoginFailed = "LoginFailed";
    public const string UserLockedOut = "UserLockedOut";
    public const string LoggedOut = "LoggedOut";
    public const string CustomerRegistered = "CustomerRegistered";
    public const string EmailVerified = "EmailVerified";
    public const string VerificationCodeIssued = "VerificationCodeIssued";
    public const string VerificationCodeRejected = "VerificationCodeRejected";
    public const string PasswordRejected = "PasswordRejected";
    public const string PinSet = "PinSet";
    public const string PinRejected = "PinRejected";
    public const string PinLocked = "PinLocked";
    public const string CustomerProfileUpdated = "CustomerProfileUpdated";
    public const string CustomerStatusChanged = "CustomerStatusChanged";
    public const string TransactionLimitChanged = "TransactionLimitChanged";
    public const string AccountOpened = "AccountOpened";
    public const string AccountStatusChanged = "AccountStatusChanged";
    public const string IntegrityCheckFailed = "IntegrityCheckFailed";
}
