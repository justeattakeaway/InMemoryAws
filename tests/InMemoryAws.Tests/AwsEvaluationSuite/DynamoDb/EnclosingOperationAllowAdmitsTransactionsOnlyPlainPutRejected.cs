// Translated from behavioral/dynamodb/check_enclosing_operation_allow_admits_transactions_only_plain_put_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.DynamoDBv2.Model;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using DynamoTag = Amazon.DynamoDBv2.Model.Tag;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.enclosing-operation-allow-admits-transactions-only-plain-put-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class EnclosingOperationAllowAdmitsTransactionsOnlyPlainPutRejected
{
    private const string Check = "enclosing-operation-allow-admits-transactions-only-plain-put-rejected";

    private const string PolicyName = "transactions-only";
    private const string PutNotAllowed = " because no identity-based policy allows the dynamodb:PutItem action";
    private static readonly (string, string) StaleToken = ("UnrecognizedClientException", "The security token included in the request is invalid.");

    /// <summary>
    /// An Allow on PutItem and GetItem conditioned on dynamodb:EnclosingOperation admits them inside
    /// TransactWriteItems and TransactGetItems only; the same principal's bare PutItem is denied.
    /// Reference:
    /// https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/transaction-apis-iam.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.enclosing-operation-allow-admits-transactions-only-plain-put-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var iam = ctx.Iam;
        var me = (await ctx.Sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Arn;
        var partition = me.Split(":").ToList()[1];

        var table = FidelityContext.UniqueName("sim2real-encop-only-");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            AttributeDefinitions = [new AttributeDefinition { AttributeName = "order_id", AttributeType = "S" }],
            KeySchema = [new KeySchemaElement { AttributeName = "order_id", KeyType = "HASH" }],
            BillingMode = "PAY_PER_REQUEST",
            Tags = [new DynamoTag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(Teardown(() => ddb.DeleteTableAsync(new DeleteTableRequest { TableName = table }), "ResourceNotFoundException"));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);
        var tableArn = (await ddb.DescribeTableAsync(new DescribeTableRequest { TableName = table })).Table.TableArn;

        var role = Py.Head(FidelityContext.UniqueName("sim2real-encop-only-"), 64);
        var roleArn = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = role,
            AssumeRolePolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Action"] = "sts:AssumeRole",
                    ["Principal"] = new JsonObject { ["AWS"] = $"arn:{partition}:iam::{ctx.Account}:root" },
                }),
            }),
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Role.Arn;
        ctx.OnCleanup(Teardown(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = role }), "NoSuchEntity"));
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = role,
            PolicyName = PolicyName,
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Action"] = new JsonArray("dynamodb:PutItem", "dynamodb:GetItem", "dynamodb:ConditionCheckItem"),
                    ["Resource"] = tableArn,
                    ["Condition"] = new JsonObject
                    {
                        ["ForAnyValue:StringEquals"] = new JsonObject
                        {
                            ["dynamodb:EnclosingOperation"] = new JsonArray("TransactWriteItems", "TransactGetItems"),
                        },
                    },
                }),
            }),
        });
        ctx.OnCleanup(Teardown(
            () => iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = role, PolicyName = PolicyName }),
            "NoSuchEntity"));

        var sts = ctx.Sts;
        var assumed = await AfterPropagation(
            () => sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = "encop-only" }),
            "AssumeRole",
            (code, msg) => code == "AccessDenied" && msg.Contains("not authorized to perform: sts:AssumeRole", StringComparison.Ordinal));
        var c = assumed.Credentials;
        var scoped = ctx.DynamoClient(credentials: c);

        var inTxn = new Dictionary<string, AttributeValue> { ["order_id"] = S("inside-transaction"), ["total"] = N("42") };
        await AfterPropagation(
            () => scoped.TransactWriteItemsAsync(new TransactWriteItemsRequest
            {
                TransactItems = [new TransactWriteItem { Put = new Put { TableName = table, Item = inTxn } }],
            }),
            "TransactWriteItems Put under the transactions-only Allow",
            (code, msg) => StaleToken == (code, msg) || (code == "AccessDeniedException" && msg.EndsWith(PutNotAllowed, StringComparison.Ordinal)));
        var got = ((await scoped.TransactGetItemsAsync(new TransactGetItemsRequest
        {
            TransactItems = 
            [
                new TransactGetItem
                {
                    Get = new Get { TableName = table, Key = new Dictionary<string, AttributeValue> { ["order_id"] = inTxn["order_id"] } },
                },
            ],
        })).Responses ?? []);
        Ensure(
            Py.Equal(got.Select(r => (r.Item ?? [])).ToList(), new List<Dictionary<string, AttributeValue>> { inTxn }),
            $"TransactGetItems by the same role must return the transactional write {Py.Repr(inTxn)}; got {Py.Repr(got)}");

        var bare = new Dictionary<string, AttributeValue> { ["order_id"] = S("outside-transaction"), ["total"] = N("7") };
        var (code, message) = await Denial(() => scoped.PutItemAsync(new PutItemRequest { TableName = table, Item = bare }));
        var clause = " is not authorized to perform: dynamodb:PutItem on resource: ";
        Ensure(
            code == "AccessDeniedException",
            $"a bare PutItem has no enclosing transaction and must be AccessDeniedException; got {Py.Repr(code)}");
        Ensure(
            message.StartsWith("User: ", StringComparison.Ordinal) && message.EndsWith(PutNotAllowed, StringComparison.Ordinal) && message.Contains(clause, StringComparison.Ordinal),
            $"the bare PutItem denial must read 'User: <principal>{clause}<table>{PutNotAllowed}'; got {Py.Repr(message)}");

        var stored = await ddb.GetItemAsync(new GetItemRequest
        {
            TableName = table,
            Key = new Dictionary<string, AttributeValue> { ["order_id"] = bare["order_id"] },
            ConsistentRead = true,
        });
        Ensure(stored.Item is null, $"the denied bare PutItem stored {Py.Repr((stored.Item ?? []))}");
        var kept = await ddb.GetItemAsync(new GetItemRequest
        {
            TableName = table,
            Key = new Dictionary<string, AttributeValue> { ["order_id"] = inTxn["order_id"] },
            ConsistentRead = true,
        });
        Ensure(Py.Equal((kept.Item ?? []), inTxn), $"the transactional item must be unchanged after the denial; got {Py.Repr((kept.Item ?? []))}");
    }

    /// <summary>
    /// (code, message) the call is refused with; an accepted call raises AssertionError.
    /// </summary>
    private static async Task<(string, string)> Denial<T>(Func<Task<T>> fn)
    {
        T outValue;
        try
        {
            outValue = await fn();
        }
        catch (AmazonServiceException exc)
        {
            return (exc.ErrorCode, exc.Message);
        }

        throw Fail($"expected an access denial, but the call returned {Py.Repr(outValue)}");
    }

    /// <summary>
    /// Retry `fn` with backoff while `pending(code, message)` holds, as it does for the refusal a fresh
    /// role or policy gives until IAM has propagated it; at most `attempts` calls.
    /// </summary>
    private static async Task<T> AfterPropagation<T>(Func<Task<T>> fn, string label, Func<string, string, bool> pending, int attempts = 10)
    {
        var pause = 1.0;

        foreach (var n in Enumerable.Range(0, attempts))
        {
            try
            {
                return await fn();
            }
            catch (AmazonServiceException exc)
            {
                var got = (exc.ErrorCode, exc.Message ?? "");

                if (!pending(got.ErrorCode, got.Item2) || n == attempts - 1)
                {
                    throw new FidelityAssertionException($"{label}: {Py.Repr(got)}", exc);
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(pause));
            pause = Math.Min(pause * 2, 16.0);
        }

        throw Fail($"{label}: no attempt was made");
    }
}
