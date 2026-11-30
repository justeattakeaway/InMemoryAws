// Translated from behavioral/dynamodb/check_ddb_ltr_list_tables_limit_over_100_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.TableInventory;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-ltr-list-tables-limit-over-100-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbLtrListTablesLimitOver100Rejected
{
    private const string Check = "ddb-ltr-list-tables-limit-over-100-rejected";

    /// <summary>
    /// ListTables with Limit=101 is refused with ValidationException and its exact message;
    /// Limit=100 is accepted and lists the probe table.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-ltr-list-tables-limit-over-100-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = FidelityContext.UniqueName("sim2real-ddb-ltr-lim-");
        await Create(ctx, ddb, Check, name);
        await Active(ddb, name);

        var (code, message) = await Error(() => ddb.ListTablesAsync(new ListTablesRequest { Limit = OverLimit }));
        Ensure(code == "ValidationException", $"ListTables(Limit=101) raised {Py.Repr(code)}, expected ValidationException");
        var expectedMessage =
            "1 validation error detected: Value '101' at 'limit' failed to satisfy constraint: " +
            "Member must have value less than or equal to 100";
        Ensure(message == expectedMessage, $"ListTables(Limit=101) message was {Py.Repr(message)}, expected {Py.Repr(expectedMessage)}");

        var page = await ddb.ListTablesAsync(new ListTablesRequest { Limit = 100, ExclusiveStartTableName = name[..^1] });
        var names = page.TableNames ?? [];
        Ensure(names.Count <= 100, $"Limit=100 returned {names.Count} names");
        Ensure(names.Contains(name), $"ListTables(Limit=100) starting just before {Py.Repr(name)} returned {Py.Repr(names.Take(5).ToList())}");
    }

    /// <summary>A field, so the SDK's analyzers don't reject the literal constraint violation.</summary>
    private static readonly int OverLimit = 101;
}
