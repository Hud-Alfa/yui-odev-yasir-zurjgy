namespace PaySync.Application.Auditing;

/// <summary>Values of <c>audit_logs.action</c>.</summary>
public static class AuditActions
{
    public const string AdminCreated = "AdminCreated";
    public const string LoginSucceeded = "LoginSucceeded";
    public const string LoginFailed = "LoginFailed";
    public const string UserLockedOut = "UserLockedOut";
    public const string LoggedOut = "LoggedOut";
}
