using System.Globalization;
using System.Net;
using PaySync.Domain.Customers;
using PaySync.Infrastructure.Identity;

namespace PaySync.IntegrationTests;

// Who may call these endpoints is in AccessTests.
[Collection(CustomerTestGroup.Name)]
public sealed class CustomerTests(CodeFixture fixture)
{
    private readonly AuthDatabase _db = fixture.Database;
    private readonly HttpClient _http = fixture.Http;

    [Fact]
    public async Task Customer_signs_in_once_an_admin_has_approved_the_verified_email()
    {
        var (admin, token) = await AddAdminAsync();
        var email = $"{Guid.NewGuid():N}@example.test";
        var id = (await (await _http.RegisterAsync(email)).ReadJsonAsync()).GetProperty("customerId").GetGuid();

        await (await DecideAsync(id, "approve", token))
            .AssertProblemAsync(HttpStatusCode.UnprocessableEntity, "EMAIL_NOT_VERIFIED");
        Assert.Equal(["PendingApproval"], await ReadStatusAsync(id));
        Assert.Empty(await ReadDecisionsAsync(id));

        await _http.VerifyEmailAsync(email, (await fixture.Emails.TakeAsync(email)).Code);
        var approved = await DecideAsync(id, "approve", token);

        Assert.Equal(HttpStatusCode.OK, approved.StatusCode);
        Assert.Equal("Active", (await approved.ReadJsonAsync()).GetProperty("status").GetString());
        Assert.Equal([$"{admin.Id} PendingApproval Active"], await ReadDecisionsAsync(id));
        Assert.Equal(HttpStatusCode.OK, (await _http.LoginAsync(email, AuthDatabase.Password)).StatusCode);
    }

    [Theory]
    [InlineData("approve", CustomerStatus.PendingApproval, CustomerStatus.Active)]
    [InlineData("reject", CustomerStatus.PendingApproval, CustomerStatus.Rejected)]
    [InlineData("suspend", CustomerStatus.Active, CustomerStatus.Suspended)]
    [InlineData("reactivate", CustomerStatus.Suspended, CustomerStatus.Active)]
    public async Task Decision_needs_the_right_status_and_is_audited(
        string decision, CustomerStatus from, CustomerStatus to)
    {
        var (admin, token) = await AddAdminAsync();
        foreach (var status in Enum.GetValues<CustomerStatus>())
        {
            var id = (await _db.AddCustomerAsync(status)).CustomerId!.Value;

            var response = await DecideAsync(id, decision, token);

            if (status == from)
            {
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                Assert.Equal($"{to}", (await response.ReadJsonAsync()).GetProperty("status").GetString());
                Assert.Equal([$"{to}"], await ReadStatusAsync(id));
                Assert.Equal(
                    [$"{admin.Id} {from} {to}" + (decision == "approve" ? "" : " Because")],
                    await ReadDecisionsAsync(id));
            }
            else
            {
                await response.AssertProblemAsync(HttpStatusCode.Conflict, "INVALID_STATE_TRANSITION");
                Assert.Equal([$"{status}"], await ReadStatusAsync(id));
                Assert.Empty(await ReadDecisionsAsync(id));
            }
        }
    }

    [Fact]
    public async Task Only_one_of_two_parallel_decisions_counts()
    {
        var (_, token) = await AddAdminAsync();
        var id = (await _db.AddCustomerAsync(CustomerStatus.PendingApproval)).CustomerId!.Value;

        var responses = await Task.WhenAll(DecideAsync(id, "approve", token), DecideAsync(id, "reject", token));

        Assert.Equal(
            [HttpStatusCode.OK, HttpStatusCode.Conflict], responses.Select(r => r.StatusCode).Order());
        Assert.Single(await ReadDecisionsAsync(id));
    }

    [Fact]
    public async Task Profile_update_with_an_old_version_is_rejected()
    {
        var customer = await _db.AddCustomerAsync(CustomerStatus.Active);
        var id = customer.CustomerId!.Value;
        var path = $"/api/v1/customers/{id}";
        var token = await _db.AddTokenAsync(customer);
        var (_, adminToken) = await AddAdminAsync();
        var profile = await (await _http.SendAsync(HttpMethod.Get, path, token)).ReadJsonAsync();
        Assert.Equal(id, profile.GetProperty("id").GetGuid());
        Assert.Equal(customer.Email, profile.GetProperty("email").GetString());
        var version = profile.GetProperty("version").GetUInt32();

        var response = await UpdateAsync(token, " Grace ", version);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        profile = await response.ReadJsonAsync();
        Assert.Equal("Grace", profile.GetProperty("firstName").GetString());
        Assert.Equal("+905551112233", profile.GetProperty("phone").GetString());
        await AssertConflictAsync(UpdateAsync(adminToken, "Lost", version));
        // The version in the answer is the new one, and admins can update the profile too.
        version = profile.GetProperty("version").GetUInt32();
        response = await UpdateAsync(adminToken, "Edsger", version);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        version = (await response.ReadJsonAsync()).GetProperty("version").GetUInt32();

        // Another change commits while the request waits for the row.
        Task<HttpResponseMessage> request;
        await using (var blocker = await _db.OpenAsync())
        {
            await blocker.ExecuteAsync($"UPDATE customers SET phone = NULL WHERE id = '{id}'");
            request = UpdateAsync(token, "Lost", version);
            await blocker.WaitForBlockedAsync();
            await blocker.ExecuteAsync("COMMIT");
        }

        await AssertConflictAsync(request);
        Assert.Equal(
            ["Edsger Hopper none true"],
            await _db.QueryAsync(
                $"""
                SELECT concat_ws(' ', first_name, last_name, coalesce(phone, 'none'), (updated_at > created_at)::text)
                FROM customers WHERE id = '{id}'
                """));

        Task<HttpResponseMessage> UpdateAsync(string caller, string firstName, uint readVersion) => _http.SendAsync(
            HttpMethod.Put, path, caller,
            new { firstName, lastName = "Hopper", phone = "+905551112233", version = readVersion });

        static async Task AssertConflictAsync(Task<HttpResponseMessage> request) =>
            await (await request).AssertProblemAsync(HttpStatusCode.Conflict, "CONCURRENCY_CONFLICT");
    }

    [Fact]
    public async Task Profile_update_is_audited_with_only_the_names_of_the_changed_fields()
    {
        var customer = await _db.AddCustomerAsync(CustomerStatus.Active);
        var id = customer.CustomerId!.Value;
        var token = await _db.AddTokenAsync(customer);
        var (admin, adminToken) = await AddAdminAsync();
        var oldVersion = await ReadVersionAsync(id);

        await UpdateAsync(token, "Grace", "+905551112233");
        // Equal once it is trimmed.
        await UpdateAsync(token, " Grace ", "+905551112233");
        await UpdateAsync(adminToken, "Grace", phone: null);
        await UpdateAsync(adminToken, "Edsger", phone: null);
        await (await SendAsync(adminToken, "Lost", phone: null, oldVersion))
            .AssertProblemAsync(HttpStatusCode.Conflict, "CONCURRENCY_CONFLICT");

        // The whole details, so they contain no values.
        Assert.Equal(
            [
                $$"""{{customer.Id}} {"changedFields": ["firstName", "lastName", "phone"]}""",
                $$"""{{admin.Id}} {"changedFields": ["phone"]}""",
                $$"""{{admin.Id}} {"changedFields": ["firstName"]}""",
            ],
            await _db.QueryAsync(
                $"""
                SELECT concat_ws(' ', actor_user_id, details) FROM audit_logs
                WHERE action = 'CustomerProfileUpdated' AND entity_type = 'Customer' AND entity_id = '{id}'
                ORDER BY occurred_at
                """));

        async Task UpdateAsync(string caller, string firstName, string? phone)
        {
            var response = await SendAsync(caller, firstName, phone, await ReadVersionAsync(id));
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        Task<HttpResponseMessage> SendAsync(string caller, string firstName, string? phone, uint version) =>
            _http.SendAsync(
                HttpMethod.Put, $"/api/v1/customers/{id}", caller,
                new { firstName, lastName = "Hopper", phone, version });
    }

    [Fact]
    public async Task Admin_filters_and_pages_the_customers()
    {
        var (_, token) = await AddAdminAsync();
        var oldest = await AddAsync(CustomerStatus.Active, "2026-01-01");
        // Created at the same time, so the ID decides.
        var middle = await AddAsync(CustomerStatus.Suspended, "2026-01-02");
        var newest = await AddAsync(CustomerStatus.Active, "2026-01-02");
        await _db.AddCustomerAsync(CustomerStatus.Active);
        var number = (await _db.QueryAsync(
            $"SELECT customer_number FROM customers WHERE id = '{middle.CustomerId}'")).Single();

        // The name is a part of "Ada Page_100%".
        const string Name = "name=DA%20page_";
        await AssertListAsync($"{Name}&pageSize=2", hasNext: true, newest, middle);
        await AssertListAsync($"{Name}&pageSize=2&page=2", hasNext: false, oldest);
        await AssertListAsync($"{Name}&sort=createdAt", hasNext: false, oldest, middle, newest);
        await AssertListAsync($"{Name}&status=Suspended", hasNext: false, middle);
        // No wildcards.
        await AssertListAsync("name=a%25P", hasNext: false);
        await AssertListAsync("name=Page__00", hasNext: false);
        await AssertListAsync($"email={newest.Email!.ToUpperInvariant()}", hasNext: false, newest);
        await AssertListAsync($"email={newest.Email[1..]}", hasNext: false);
        await AssertListAsync($"customerNumber={number}", hasNext: false, middle);

        async Task<User> AddAsync(CustomerStatus status, string createdAt)
        {
            var customer = await _db.AddCustomerAsync(status);
            await _db.ExecuteAsync(
                $"UPDATE customers SET last_name = 'Page_100%', created_at = '{createdAt}Z' WHERE id = '{customer.CustomerId}'");
            return customer;
        }

        async Task AssertListAsync(string query, bool hasNext, params User[] expected)
        {
            var response = await _http.SendAsync(HttpMethod.Get, $"/api/v1/customers?{query}", token);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var body = await response.ReadJsonAsync();
            Assert.Equal(
                expected.Select(u => u.CustomerId),
                body.GetProperty("items").EnumerateArray().Select(c => (Guid?)c.GetProperty("id").GetGuid()));
            Assert.Equal(hasNext, body.GetProperty("hasNext").GetBoolean());
        }
    }

    [Fact]
    public async Task Nothing_changes_when_the_audit_record_cannot_be_written()
    {
        var (_, token) = await AddAdminAsync();
        var customer = await _db.AddCustomerAsync(CustomerStatus.Active);
        var account = await _db.AddAccountAsync(customer);
        const string State =
            "SELECT to_jsonb(c)::text FROM customers c UNION ALL SELECT to_jsonb(a)::text FROM accounts a ORDER BY 1";
        var before = await _db.QueryAsync(State);
        var version = await ReadVersionAsync(customer.CustomerId!.Value);

        await _db.ExecuteAsync("REVOKE INSERT ON audit_logs FROM paysync_app");
        try
        {
            await AssertFailedAsync(DecideAsync(customer.CustomerId.Value, "suspend", token));
            await AssertFailedAsync(_http.SendAsync(
                HttpMethod.Put, $"/api/v1/customers/{customer.CustomerId}", token,
                new { firstName = "Lost", lastName = "Hopper", version }));
            await AssertFailedAsync(_http.SendAsync(
                HttpMethod.Post, $"/api/v1/customers/{customer.CustomerId}/accounts", token, new { currency = "TRY" }));
            await AssertFailedAsync(_http.SendAsync(
                HttpMethod.Patch, $"/api/v1/accounts/{account}/status", token,
                new { status = "Passive", reason = "Because" }));
        }
        finally
        {
            await _db.ExecuteAsync("GRANT INSERT ON audit_logs TO paysync_app");
        }

        Assert.Equal(before, await _db.QueryAsync(State));

        static async Task AssertFailedAsync(Task<HttpResponseMessage> request) =>
            await (await request).AssertProblemAsync(HttpStatusCode.InternalServerError, "INTERNAL_ERROR");
    }

    private async Task<(User Admin, string Token)> AddAdminAsync()
    {
        var admin = await _db.AddAdminAsync();
        return (admin, await _db.AddTokenAsync(admin));
    }

    private Task<HttpResponseMessage> DecideAsync(Guid id, string decision, string token) => _http.SendAsync(
        HttpMethod.Post, $"/api/v1/customers/{id}/{decision}", token,
        decision == "approve" ? null : new { reason = "Because" });

    private async Task<uint> ReadVersionAsync(Guid id) =>
        uint.Parse(
            (await _db.QueryAsync($"SELECT xmin::text FROM customers WHERE id = '{id}'")).Single(),
            CultureInfo.InvariantCulture);

    private Task<List<string>> ReadStatusAsync(Guid id) =>
        _db.QueryAsync($"SELECT status FROM customers WHERE id = '{id}'");

    private Task<List<string>> ReadDecisionsAsync(Guid id) => _db.QueryAsync(
        $"""
        SELECT concat_ws(' ', actor_user_id, details->>'from', details->>'to', details->>'reason') FROM audit_logs
        WHERE action = 'CustomerStatusChanged' AND entity_type = 'Customer' AND entity_id = '{id}'
        """);
}
