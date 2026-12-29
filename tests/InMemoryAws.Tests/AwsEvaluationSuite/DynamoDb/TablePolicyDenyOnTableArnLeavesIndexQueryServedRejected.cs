// Translated from behavioral/dynamodb/check_table_policy_deny_on_table_arn_leaves_index_query_served_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.table-policy-deny-on-table-arn-leaves-index-query-served-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class TablePolicyDenyOnTableArnLeavesIndexQueryServedRejected
{
    private const string Check = "table-policy-deny-on-table-arn-leaves-index-query-served-rejected";
    // A table's resource policy takes effect some time after the put returns; every wait below
    // polls its own condition with backoff inside this bound.
    private const double EnforceBudgetSeconds = 600.0;
    private const double HoldBudgetSeconds = 180.0;
    private const string Gsi = "bySize";

    /// <summary>
    /// A table policy Deny on dynamodb:Query naming only the table ARN refuses Query on the base
    /// table but not on its GSI, whose ARN the statement does not cover; deleting the policy lets the
    /// base-table Query through again.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.table-policy-deny-on-table-arn-leaves-index-query-served-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var caller = ctx.CallerArn;
        var table = FidelityContext.UniqueName("sim2real-tbldeny-");

        var created = await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            KeySchema = [new KeySchemaElement("sku", KeyType.HASH)],
            AttributeDefinitions =
            [
                new AttributeDefinition("sku", ScalarAttributeType.S),
                new AttributeDefinition("size_band", ScalarAttributeType.S),
            ],
            GlobalSecondaryIndexes =
            [
                new GlobalSecondaryIndex
                {
                    IndexName = Gsi,
                    KeySchema = [new KeySchemaElement("size_band", KeyType.HASH)],
                    Projection = new Projection { ProjectionType = ProjectionType.KEYS_ONLY },
                },
            ],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(Teardown(() => DeleteAndWait(ddb, table), "ResourceNotFoundException"));
        var tableArn = created.TableDescription.TableArn;
        Ensure(
            tableArn == $"arn:{tableArn.Split(':')[1]}:dynamodb:{ctx.Region}:{ctx.Account}:table/{table}",
            $"CreateTable returned a table ARN of unexpected form: {Py.Repr(tableArn)}");
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        await ddb.PutItemAsync(table, Item(("sku", S("box-1")), ("size_band", S("large"))));
        await ddb.PutItemAsync(table, Item(("sku", S("box-2")), ("size_band", S("large"))));
        await ddb.PutItemAsync(table, Item(("sku", S("box-3")), ("size_band", S("small"))));
        var boxOne = new[] { Item(("sku", S("box-1")), ("size_band", S("large"))) };
        Ensure(
            Py.Equal(await BaseQuery(ddb, table), boxOne),
            "before any policy the base-table Query did not return box-1");

        // The GSI is eventually consistent with the table: poll until both large items are indexed.
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(120);
        List<string> listed;
        while (!(listed = await GsiQuery(ddb, table)).SequenceEqual(["box-1", "box-2"]))
        {
            Ensure(FidelityTime.UtcNow < deadline, $"before any policy the GSI Query returned {Py.Repr(listed)}");
            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        ctx.OnCleanup(Teardown(
            () => PastHold(() => ddb.DeleteResourcePolicyAsync(new DeleteResourcePolicyRequest { ResourceArn = tableArn }), HoldBudgetSeconds),
            "PolicyNotFoundException"));
        var deny = Policy("NoQueryOnTheTableItself", "Deny", caller, "dynamodb:Query", tableArn);

        Task<PutResourcePolicyResponse> PutPolicy(string policy) =>
            ddb.PutResourcePolicyAsync(new PutResourcePolicyRequest { ResourceArn = tableArn, Policy = policy });

        // A different document first, so the Deny's revision is compared with another one.
        var earlier = Revision(await PutPolicy(Policy("ReadDescriptionOnly", "Allow", caller, "dynamodb:DescribeTable", tableArn)));
        var denyRev = Revision(await PastHold(() => PutPolicy(deny), HoldBudgetSeconds));
        Ensure(denyRev != earlier, "a changed policy document kept the earlier RevisionId");
        var repeat = Revision(await PastHold(() => PutPolicy(deny), HoldBudgetSeconds));
        Ensure(repeat == denyRev, "putting the identical document again changed its RevisionId");

        deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(EnforceBudgetSeconds);
        var pause = 2.0;
        (string? Code, string? Message) refused;
        while (true)
        {
            var error = await FidelityContext.CaptureError(() => BaseQuery(ddb, table));
            if (error is not null)
            {
                refused = error.CodeAndMessage();
                break;
            }

            Ensure(
                FidelityTime.UtcNow < deadline,
                $"the Deny on the table's Query was not enforced within {Py.Repr(EnforceBudgetSeconds)}s");
            await FidelityTime.Delay(TimeSpan.FromSeconds(pause));
            pause = Math.Min(pause * 2, 30.0);
        }

        var expected = (
            "AccessDeniedException",
            $"User: {caller} is not authorized to perform: dynamodb:Query on resource: {tableArn} " +
            "with an explicit deny in a resource-based policy");
        Ensure(refused == expected, $"the base-table Query answered {Py.Repr(refused)}, expected {Py.Repr(expected)}");

        var onGsi = await GsiQuery(ddb, table);
        Ensure(
            onGsi.SequenceEqual(["box-1", "box-2"]),
            $"Query on the GSI, whose ARN the Deny does not name, returned {Py.Repr(onGsi)}");

        await PastHold(() => ddb.DeleteResourcePolicyAsync(new DeleteResourcePolicyRequest { ResourceArn = tableArn }), HoldBudgetSeconds);
        deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(EnforceBudgetSeconds);
        pause = 2.0;
        List<Dictionary<string, AttributeValue>>? restored;
        while (true)
        {
            (restored, var error) = await FidelityContext.Capture(() => BaseQuery(ddb, table));
            if (error is null)
            {
                break;
            }

            if (error.Code != "AccessDeniedException")
            {
                throw error.Exception;
            }

            Ensure(
                FidelityTime.UtcNow < deadline,
                $"the base-table Query stayed denied {Py.Repr(EnforceBudgetSeconds)}s after the policy was deleted");
            await FidelityTime.Delay(TimeSpan.FromSeconds(pause));
            pause = Math.Min(pause * 2, 30.0);
        }

        Ensure(
            Py.Equal(restored, boxOne),
            $"after the policy was deleted the base-table Query returned {Py.Repr(restored)}");
    }

    /// <summary>A cleanup running <paramref name="undo"/>; only the named not-found codes count as already gone.</summary>
    private static Func<Task> Teardown(Func<Task> undo, params string[] notFound) => async () =>
    {
        var error = await FidelityContext.CaptureError(undo);
        if (error is not null && !notFound.Contains(error.Code))
        {
            throw error.Exception;
        }
    };

    /// <summary>Call <paramref name="call"/>, retrying while the table answers ResourceInUseException after a policy change.</summary>
    private static async Task<T> PastHold<T>(Func<Task<T>> call, double budgetSeconds)
        where T : class
    {
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(budgetSeconds);
        var pause = 2.0;
        while (true)
        {
            var (response, error) = await FidelityContext.Capture(call);
            if (error is null)
            {
                return response!;
            }

            if (error.Code != "ResourceInUseException")
            {
                throw error.Exception;
            }

            if (FidelityTime.UtcNow > deadline)
            {
                throw Fail($"still in use after {Py.Repr(budgetSeconds)}s: {error}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(pause));
            pause = Math.Min(pause * 2, 20.0);
        }
    }

    private static async Task DeleteAndWait(IAmazonDynamoDB ddb, string name)
    {
        await PastHold(() => ddb.DeleteTableAsync(name), HoldBudgetSeconds);
        await ddb.WaitForTableNotExists(name, delaySeconds: 2, maxAttempts: 120);
    }

    /// <summary>A policy document of one statement.</summary>
    private static string Policy(string sid, string effect, string caller, string action, string resource) =>
        ResourcePolicyChecks.Dumps(new System.Text.Json.Nodes.JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new System.Text.Json.Nodes.JsonArray(new System.Text.Json.Nodes.JsonObject
            {
                ["Sid"] = sid,
                ["Effect"] = effect,
                ["Principal"] = new System.Text.Json.Nodes.JsonObject { ["AWS"] = caller },
                ["Action"] = action,
                ["Resource"] = resource,
            }),
        });

    /// <summary>The RevisionId a PutResourcePolicy answer carries, checked against its modeled length 1-255.</summary>
    private static string Revision(PutResourcePolicyResponse answer)
    {
        var rev = answer.RevisionId;
        Ensure(
            rev is { Length: >= 1 and <= 255 },
            $"PutResourcePolicy returned RevisionId {Py.Repr(rev)}, not a string of 1-255 characters");
        return rev;
    }

    private static async Task<List<Dictionary<string, AttributeValue>>> BaseQuery(IAmazonDynamoDB ddb, string table) =>
        (await ddb.QueryAsync(new QueryRequest
        {
            TableName = table,
            ConsistentRead = true,
            KeyConditionExpression = "sku = :s",
            ExpressionAttributeValues = Item((":s", S("box-1"))),
        })).Items ?? [];

    private static async Task<List<string>> GsiQuery(IAmazonDynamoDB ddb, string table)
    {
        var items = (await ddb.QueryAsync(new QueryRequest
        {
            TableName = table,
            IndexName = Gsi,
            KeyConditionExpression = "size_band = :b",
            ExpressionAttributeValues = Item((":b", S("large"))),
        })).Items;
        return Sorted((items ?? []).Select(i => i["sku"].S));
    }
}
