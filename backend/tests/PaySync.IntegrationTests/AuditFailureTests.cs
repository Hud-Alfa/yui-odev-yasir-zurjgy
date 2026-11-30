using System.Net;

namespace PaySync.IntegrationTests;

// Without a privilege on audit_logs every audit write fails, so nothing else may change either.
public sealed class AuditFailureTests(AuthDatabase db) : IClassFixture<AuthDatabase>
{
    [Fact]
    public async Task Nothing_changes_when_the_audit_record_cannot_be_written()
    {
        var admin = await db.AddAdminAsync();
        var token = await db.AddTokenAsync(admin);
        var state =
            $"""
            SELECT concat_ws(' ', (SELECT count(*) FROM audit_logs), (SELECT count(*) FROM sessions),
                (SELECT count(*) FROM sessions WHERE revoked_at IS NOT NULL), u.access_failed_count,
                u.lockout_end, u.concurrency_stamp)
            FROM users u WHERE id = '{admin.Id}'
            """;
        // One more wrong password would lock the account, which writes two audit records.
        await db.ExecuteAsync($"UPDATE users SET access_failed_count = 4 WHERE id = '{admin.Id}'");
        var before = await db.QueryAsync(state);
        Assert.Equal([$"0 1 0 4 {admin.ConcurrencyStamp}"], before);
        using var api = await ApiClient.StartAsync(db.AppConnection);
        using var http = new HttpClient { BaseAddress = api.BaseAddress };

        await db.ExecuteAsync("REVOKE INSERT ON audit_logs FROM paysync_app");
        await AssertFailedAsync(http.LoginAsync(admin.Email!, AuthDatabase.Password));
        await AssertFailedAsync(http.LoginAsync(admin.Email!, "wrong password"));
        await AssertFailedAsync(http.LoginAsync("nobody@example.test", "wrong password"));
        await AssertFailedAsync(http.LogoutAsync(token));
        Assert.Equal(before, await db.QueryAsync(state));

        // The same requests work with the privilege back, so it was the only thing missing.
        await db.ExecuteAsync("GRANT INSERT ON audit_logs TO paysync_app");
        Assert.Equal(HttpStatusCode.NoContent, (await http.LogoutAsync(token)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await http.LoginAsync(admin.Email!, AuthDatabase.Password)).StatusCode);
    }

    private static async Task AssertFailedAsync(Task<HttpResponseMessage> request) =>
        await (await request).AssertProblemAsync(HttpStatusCode.InternalServerError, "INTERNAL_ERROR");
}
