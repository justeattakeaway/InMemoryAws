// Translated from behavioral/dynamodb/check_return_values_none_condition_denies_all_old_on_condition_check_rejected.py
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

/// <summary>dynamodb.return-values-none-condition-denies-all-old-on-condition-check-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ReturnValuesNoneConditionDeniesAllOldOnConditionCheckRejected
{
    private const string Check = "return-values-none-condition-denies-all-old-on-condition-check-rejected";

    private const string InlinePolicy = "return-values-none";
    private static readonly (string, string) UnknownSession = ("UnrecognizedClientException", "The security token included in the request is invalid.");
    private static string NotAllowed(string action) => $" because no identity-based policy allows the dynamodb:{action} action";

    /// <summary>
    /// An Allow conditioned on dynamodb:ReturnValues=NONE (IfExists) denies a transaction whose
    /// ConditionCheck asks for ALL_OLD on failure, and its Put is not applied; with NONE it commits.
    /// Reference:
    /// https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/transaction-apis-iam.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.return-values-none-condition-denies-all-old-on-condition-check-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var iam = ctx.Iam;
        var runnerArn = (await ctx.Sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Arn;
        var partition = runnerArn.Split(":").ToList()[1];

        var table = FidelityContext.UniqueName("sim2real-rvnone-");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            AttributeDefinitions = [new AttributeDefinition { AttributeName = "acct", AttributeType = "S" }],
            KeySchema = [new KeySchemaElement { AttributeName = "acct", KeyType = "HASH" }],
            BillingMode = "PAY_PER_REQUEST",
            Tags = [new DynamoTag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(Teardown(() => ddb.DeleteTableAsync(new DeleteTableRequest { TableName = table }), "ResourceNotFoundException"));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);
        var tableArn = (await ddb.DescribeTableAsync(new DescribeTableRequest { TableName = table })).Table.TableArn;
        var guard = new Dictionary<string, AttributeValue> { ["acct"] = S("guard") };
        await ddb.PutItemAsync(new PutItemRequest
        {
            TableName = table,
            Item = new Dictionary<string, AttributeValue>(guard) { ["open"] = new AttributeValue { BOOL = true } },
        });

        var role = Py.Head(FidelityContext.UniqueName("sim2real-rvnone-"), 64);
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
            PolicyName = InlinePolicy,
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Action"] = new JsonArray("dynamodb:ConditionCheckItem", "dynamodb:PutItem", "dynamodb:GetItem"),
                    ["Resource"] = tableArn,
                    ["Condition"] = new JsonObject { ["StringEqualsIfExists"] = new JsonObject { ["dynamodb:ReturnValues"] = "NONE" } },
                }),
            }),
        });
        ctx.OnCleanup(Teardown(
            () => iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = role, PolicyName = InlinePolicy }),
            "NoSuchEntity"));

        var sts = ctx.Sts;
        var grant = await PastIamLag(
            () => sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = "rv-none" }),
            "AssumeRole",
            (code, msg) => code == "AccessDenied" && msg.Contains("not authorized to perform: sts:AssumeRole", StringComparison.Ordinal));
        var k = grant.Credentials;
        var limited = ctx.DynamoClient(credentials: k);

        var quiet = new Dictionary<string, AttributeValue> { ["acct"] = S("committed-with-none") };
        await PastIamLag(
            () => limited.TransactWriteItemsAsync(new TransactWriteItemsRequest { TransactItems = Txn(table, guard, quiet, "NONE") }),
            "the transaction asking for NONE on condition failure",
            (code, msg) => UnknownSession == (code, msg) || (code == "AccessDeniedException" && new[]
            {
                "ConditionCheckItem",
                "PutItem",
            }.Any(action => msg.EndsWith(NotAllowed(action), StringComparison.Ordinal))));
        var seen = ((await ddb.GetItemAsync(new GetItemRequest { TableName = table, Key = quiet, ConsistentRead = true })).Item ?? []);
        Ensure(Py.Equal(seen, quiet), $"the NONE transaction must commit its Put {Py.Repr(quiet)}; read back {Py.Repr(seen)}");

        var loud = new Dictionary<string, AttributeValue> { ["acct"] = S("blocked-with-all-old") };
        var (code, message) = await RefusedWith(() => limited.TransactWriteItemsAsync(new TransactWriteItemsRequest
        {
            TransactItems = Txn(table, guard, loud, "ALL_OLD"),
        }));
        var clause = " is not authorized to perform: dynamodb:ConditionCheckItem on resource: ";
        var reason = NotAllowed("ConditionCheckItem");
        Ensure(
            code == "AccessDeniedException",
            $"ALL_OLD on the ConditionCheck falls outside ReturnValues=NONE; expected AccessDeniedException, got {Py.Repr(code)}");
        Ensure(
            message.StartsWith("User: ", StringComparison.Ordinal) && message.EndsWith(reason, StringComparison.Ordinal) && message.Contains(clause, StringComparison.Ordinal),
            $"the ConditionCheckItem denial must read 'User: <principal>{clause}<table>{reason}'; got {Py.Repr(message)}");
        var left = await ddb.GetItemAsync(new GetItemRequest { TableName = table, Key = loud, ConsistentRead = true });
        Ensure(left.Item is null, $"the denied transaction's Put must not be applied; read back {Py.Repr((left.Item ?? []))}");
    }

    /// <summary>
    /// (code, message) `fn` is refused with; raises AssertionError if it is accepted.
    /// </summary>
    private static async Task<(string, string)> RefusedWith<T>(Func<Task<T>> fn)
    {
        T resp;
        try
        {
            resp = await fn();
        }
        catch (AmazonServiceException exc)
        {
            return (exc.ErrorCode, exc.Message);
        }

        throw Fail($"expected the transaction to be denied, but it committed: {Py.Repr(resp)}");
    }

    /// <summary>
    /// Run `fn`, retrying with backoff only while `lagging(code, message)` marks the refusal a fresh role
    /// or policy gives before IAM propagates it; `tries` at most.
    /// </summary>
    private static async Task<T> PastIamLag<T>(Func<Task<T>> fn, string label, Func<string, string, bool> lagging, int tries = 10)
    {
        var wait = 1.0;

        foreach (var i in Enumerable.Range(0, tries))
        {
            try
            {
                return await fn();
            }
            catch (AmazonServiceException exc)
            {
                var seen = (exc.ErrorCode, exc.Message ?? "");

                if (!lagging(seen.ErrorCode, seen.Item2) || i == tries - 1)
                {
                    throw new FidelityAssertionException($"{label}: {Py.Repr(seen)}", exc);
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(wait));
            wait = Math.Min(wait * 2, 16.0);
        }

        throw Fail($"{label}: not attempted");
    }

    /// <summary>
    /// A ConditionCheck on the guard item beside a Put of `item`.
    /// </summary>
    private static List<TransactWriteItem> Txn(string table, Dictionary<string, AttributeValue> guardKey, Dictionary<string, AttributeValue> item, string returnValues)
    {
        return [
            new TransactWriteItem
            {
                ConditionCheck = new ConditionCheck
                {
                    TableName = table,
                    Key = guardKey,
                    ConditionExpression = "attribute_exists(#k)",
                    ExpressionAttributeNames = new Dictionary<string, string> { ["#k"] = "acct" },
                    ReturnValuesOnConditionCheckFailure = returnValues,
                },
            },
            new TransactWriteItem { Put = new Put { TableName = table, Item = item } },
        ];
    }
}
