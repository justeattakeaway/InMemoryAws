// Translated from behavioral/dynamodb/check_ddb_rbp_deleted_table_drops_out_of_the_policy_derivation.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.ResourcePolicyChecks;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-rbp-deleted-table-drops-out-of-the-policy-derivation</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbRbpDeletedTableDropsOutOfThePolicyDerivation
{
    private const string Check = "ddb-rbp-deleted-table-drops-out-of-the-policy-derivation";

    /// <summary>
    /// Deleting a table that holds a policy takes its policy with it: Get and Put on its ARN answer ResourceNotFoundException.
    /// A list-then-probe derivation of policy tables must then drop it while the surviving policy table still serves its document.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-rbp-deleted-table-drops-out-of-the-policy-derivation")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var tok = FidelityContext.UniqueName("sim2real-rbp-gone-");
        var (keep, gone, plain) = ($"{tok}-keep", $"{tok}-gone", $"{tok}-plain");
        var arns = new Dictionary<string, string>();
        foreach (var n in new[] { gone, keep, plain })
        {
            arns[n] = (await MakeTable(ctx, Check, n)).TableArn;
        }

        var keepDoc = Doc(ctx, arns[keep], ["dynamodb:GetItem"]);
        var goneDoc = Doc(ctx, arns[gone], ["dynamodb:Query"]);
        await PutPolicy(ddb, arns[keep], keepDoc);
        await PutPolicy(ddb, arns[gone], goneDoc);
        var before = await Derive(ddb, tok);
        List<string> both = [.. new[] { gone, keep }.Order(StringComparer.Ordinal)];
        Ensure(before.SequenceEqual(both), $"before the delete the derivation found {Py.Repr(before)}");

        await RetryInUse(() => ddb.DeleteTableAsync(gone));
        await ddb.WaitForTableNotExists(gone, delaySeconds: 2, maxAttempts: 60);
        var want = ("ResourceNotFoundException", $"Requested resource not found: Table: {gone} not found");
        var got = await AwaitRefusal(() => ddb.GetResourcePolicyAsync(new GetResourcePolicyRequest { ResourceArn = arns[gone] }));
        Ensure(got == want, $"GetResourcePolicy on the deleted table answered {ErrorRepr(got)}, expected {ErrorRepr(want)}");
        got = await Refusal(() => ddb.PutResourcePolicyAsync(new PutResourcePolicyRequest { ResourceArn = arns[gone], Policy = Dumps(goneDoc) }));
        Ensure(got == want, $"PutResourcePolicy on the deleted table answered {ErrorRepr(got)}, expected {ErrorRepr(want)}");

        var after = await AwaitDerivation(ddb, tok, [keep]);
        Ensure(after.SequenceEqual([keep]), $"after the delete the derivation found {Py.Repr(after)}, expected {Py.Repr(new List<string> { keep })}");
        var served = await GetPolicyOrCode(ddb, arns[keep]);
        Ensure(
            served.IsPolicy && SameMeaning(served.Document, keepDoc),
            $"the surviving table's GetResourcePolicy answered {served.Repr()}, expected its own document");
    }

    /// <summary><c>_derive</c>: every listed table this check created whose ARN answers GetResourcePolicy with a document.</summary>
    private static async Task<List<string>> Derive(IAmazonDynamoDB ddb, string tok)
    {
        var names = new List<string>();
        string? start = null;
        do
        {
            var page = await ddb.ListTablesAsync(new ListTablesRequest { ExclusiveStartTableName = start });
            names.AddRange((page.TableNames ?? []).Where(n => n.StartsWith(tok, StringComparison.Ordinal)));
            start = page.LastEvaluatedTableName;
        }
        while (!string.IsNullOrEmpty(start));

        var found = new List<string>();
        foreach (var n in names.Order(StringComparer.Ordinal))
        {
            string arn;
            try
            {
                arn = (await ddb.DescribeTableAsync(n)).Table.TableArn;
            }
            catch (ResourceNotFoundException)
            {
                continue;
            }

            if ((await GetPolicyOrCode(ddb, arn)).IsPolicy)
            {
                found.Add(n);
            }
        }

        return found;
    }

    /// <summary><c>_await_derivation</c>: poll the derivation until it reaches <paramref name="want"/>; a listing may show a deletion late.</summary>
    private static async Task<List<string>> AwaitDerivation(IAmazonDynamoDB ddb, string tok, List<string> want)
    {
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var got = await Derive(ddb, tok);
            if (got.SequenceEqual(want) || clock.Elapsed.TotalSeconds >= SettleDeadlineSeconds)
            {
                return got;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary><c>_await_refusal</c>: poll fn() while it still succeeds (a deletion may show late); the (code, message) it raises.</summary>
    private static async Task<(string? Code, string? Message)> AwaitRefusal(Func<Task> call)
    {
        var clock = FidelityTime.StartNew();
        while (true)
        {
            if (await FidelityContext.CaptureError(call) is { } error)
            {
                return (error.Code, error.Message);
            }

            if (clock.Elapsed.TotalSeconds >= SettleDeadlineSeconds)
            {
                throw Fail($"the call still succeeded {SettleDeadlineSeconds}s after the table was deleted");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }
}
