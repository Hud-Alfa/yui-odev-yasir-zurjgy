namespace PaySync.IntegrationTests;

/// <summary>
/// INSERT statements for valid rows. Overrides replace single columns with another SQL
/// literal, so a test changes only the value it is about.
/// </summary>
internal static class Rows
{
    public static string Customer(params (string Column, string Sql)[] overrides) => Insert(
        "customers",
        new()
        {
            ["id"] = $"'{MigratedDatabase.CustomerId}'",
            ["customer_number"] = "'1000000001'",
            ["first_name"] = "'Ada'",
            ["last_name"] = "'Yilmaz'",
            ["phone"] = "'+905551112233'",
            ["status"] = "'Active'",
            ["transaction_limit"] = "NULL",
            ["created_at"] = "now()",
            ["updated_at"] = "now()",
        },
        overrides);

    public static string NewCustomer(params (string Column, string Sql)[] overrides) =>
        Customer([("id", "gen_random_uuid()"), ("customer_number", "'1000000002'"), .. overrides]);

    public static string Account(params (string Column, string Sql)[] overrides) => Insert(
        "accounts",
        new()
        {
            ["id"] = $"'{MigratedDatabase.AccountId}'",
            ["account_number"] = "'100000000001'",
            ["kind"] = "'Customer'",
            ["customer_id"] = $"'{MigratedDatabase.CustomerId}'",
            ["currency"] = "'TRY'",
            ["balance"] = "0",
            ["status"] = "'Active'",
            ["version"] = "0",
            ["created_at"] = "now()",
            ["updated_at"] = "now()",
            ["closed_at"] = "NULL",
        },
        overrides);

    public static string NewAccount(params (string Column, string Sql)[] overrides) =>
        Account([("id", "gen_random_uuid()"), ("account_number", "'100000000002'"), .. overrides]);

    public static string NewSystemAccount(params (string Column, string Sql)[] overrides) =>
        NewAccount([
            ("account_number", "'000000000002'"), ("kind", "'System'"), ("customer_id", "NULL"),
            ("balance", "NULL"), ("version", "NULL"), .. overrides]);

    private static string Insert(
        string table, Dictionary<string, string> values, (string Column, string Sql)[] overrides)
    {
        foreach (var (column, sql) in overrides)
        {
            // A misspelled column would otherwise fail in the database for the wrong reason.
            Assert.Contains(column, values.Keys);
            values[column] = sql;
        }

        return $"INSERT INTO {table} ({string.Join(", ", values.Keys)}) VALUES ({string.Join(", ", values.Values)})";
    }
}
