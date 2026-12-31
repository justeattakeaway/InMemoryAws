// Translated from behavioral/dynamodb/check_enclosing_operation_deny_blocks_transact_put_but_not_plain_put_rejected.py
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

/// <summary>dynamodb.enclosing-operation-deny-blocks-transact-put-but-not-plain-put-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class EnclosingOperationDenyBlocksTransactPutButNotPlainPutRejected
{
    private const string Check = "enclosing-operation-deny-blocks-transact-put-but-not-plain-put-rejected";

    private static readonly (string, string) BadToken = ("UnrecognizedClientException", "The security token included in the request is invalid.");
    private const string ExplicitDeny = " with an explicit deny in an identity-based policy";
    private const string NoAllow = " because no identity-based policy allows the dynamodb:PutItem action";

    /// <summary>
    /// A Deny conditioned on dynamodb:EnclosingOperation refuses a Put inside TransactWriteItems, writing
    /// nothing, and a Get inside TransactGetItems; the same principal's plain PutItem and GetItem are
    /// allowed. Reference:
    /// https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/transaction-apis-iam.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.enclosing-operation-deny-blocks-transact-put-but-not-plain-put-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var iam = ctx.Iam;
        var callerArn = (await ctx.Sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Arn;
        var partition = callerArn.Split(":").ToList()[1];

        var table = FidelityContext.UniqueName("sim2real-encop-deny-");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            AttributeDefinitions = [new AttributeDefinition { AttributeName = "sku", AttributeType = "S" }],
            KeySchema = [new KeySchemaElement { AttributeName = "sku", KeyType = "HASH" }],
            BillingMode = "PAY_PER_REQUEST",
            Tags = [new DynamoTag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(Teardown(() => ddb.DeleteTableAsync(new DeleteTableRequest { TableName = table }), "ResourceNotFoundException"));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);
        var tableArn = (await ddb.DescribeTableAsync(new DescribeTableRequest { TableName = table })).Table.TableArn;

        var role = Py.Head(FidelityContext.UniqueName("sim2real-encop-deny-"), 64);
        JsonNode? trust = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Action"] = "sts:AssumeRole",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:{partition}:iam::{ctx.Account}:root" },
            }),
        };
        var roleArn = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = role,
            AssumeRolePolicyDocument = Dumps(trust),
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Role.Arn;
        ctx.OnCleanup(Teardown(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = role }), "NoSuchEntity"));
        JsonNode? policy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(
                new JsonObject
                {
                    ["Effect"] = "Deny",
                    ["Action"] = new JsonArray("dynamodb:PutItem", "dynamodb:GetItem", "dynamodb:ConditionCheckItem"),
                    ["Resource"] = tableArn,
                    ["Condition"] = new JsonObject
                    {
                        ["ForAnyValue:StringEquals"] = new JsonObject
                        {
                            ["dynamodb:EnclosingOperation"] = new JsonArray("TransactWriteItems", "TransactGetItems"),
                        },
                    },
                },
                new JsonObject { ["Effect"] = "Allow", ["Action"] = new JsonArray("dynamodb:PutItem", "dynamodb:GetItem"), ["Resource"] = tableArn }),
        };
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest { RoleName = role, PolicyName = "no-transactions", PolicyDocument = Dumps(policy) });
        ctx.OnCleanup(Teardown(
            () => iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = role, PolicyName = "no-transactions" }),
            "NoSuchEntity"));

        var sts = ctx.Sts;
        var session = await OncePropagated(
            () => sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = "encop-deny" }),
            "assuming the new role",
            (code, msg) => code == "AccessDenied" && msg.Contains("not authorized to perform: sts:AssumeRole", StringComparison.Ordinal));
        var keys = session.Credentials;
        var asRole = ctx.DynamoClient(credentials: keys);

        var plain = new Dictionary<string, AttributeValue> { ["sku"] = S("plain-put"), ["qty"] = N("3") };
        await OncePropagated(
            () => asRole.PutItemAsync(new PutItemRequest { TableName = table, Item = plain }),
            "a plain PutItem under the role's Allow",
            (code, msg) => BadToken == (code, msg) || (code == "AccessDeniedException" && msg.EndsWith(NoAllow, StringComparison.Ordinal)));
        var landed = ((await ddb.GetItemAsync(new GetItemRequest
        {
            TableName = table,
            Key = new Dictionary<string, AttributeValue> { ["sku"] = plain["sku"] },
            ConsistentRead = true,
        })).Item ?? []);
        Ensure(Py.Equal(landed, plain), $"the allowed plain PutItem must store {Py.Repr(plain)}; read back {Py.Repr(landed)}");

        var txnItem = new Dictionary<string, AttributeValue> { ["sku"] = S("txn-put"), ["qty"] = N("5") };
        var refused = await Refusal(() => asRole.TransactWriteItemsAsync(new TransactWriteItemsRequest
        {
            TransactItems = [new TransactWriteItem { Put = new Put { TableName = table, Item = txnItem } }],
        }));
        var (code, message) = refused;
        var putClause = " is not authorized to perform: dynamodb:PutItem on resource: ";
        Ensure(code == "AccessDeniedException", $"a Put enclosed in TransactWriteItems must hit the conditioned Deny; got {Py.Repr(refused)}");
        Ensure(
            message.StartsWith("User: ", StringComparison.Ordinal) && message.EndsWith(ExplicitDeny, StringComparison.Ordinal) && message.Contains(putClause, StringComparison.Ordinal),
            $"the transactional Put denial must read 'User: <principal>{putClause}<table>{ExplicitDeny}'; got {Py.Repr(message)}");

        var absent = await ddb.GetItemAsync(new GetItemRequest
        {
            TableName = table,
            Key = new Dictionary<string, AttributeValue> { ["sku"] = txnItem["sku"] },
            ConsistentRead = true,
        });
        Ensure(absent.Item is null, $"the denied transactional Put must write nothing; read back {Py.Repr((absent.Item ?? []))}");
        var readRefused = await Refusal(() => asRole.TransactGetItemsAsync(new TransactGetItemsRequest
        {
            TransactItems = 
            [
                new TransactGetItem { Get = new Get { TableName = table, Key = new Dictionary<string, AttributeValue> { ["sku"] = plain["sku"] } } },
            ],
        }));
        (code, message) = readRefused;
        var getClause = " is not authorized to perform: dynamodb:GetItem on resource: ";
        Ensure(code == "AccessDeniedException", $"a Get enclosed in TransactGetItems must hit the conditioned Deny; got {Py.Repr(readRefused)}");
        Ensure(
            message.StartsWith("User: ", StringComparison.Ordinal) && message.EndsWith(ExplicitDeny, StringComparison.Ordinal) && message.Contains(getClause, StringComparison.Ordinal),
            $"the transactional Get denial must read 'User: <principal>{getClause}<table>{ExplicitDeny}'; got {Py.Repr(message)}");
        var again = await asRole.GetItemAsync(new GetItemRequest
        {
            TableName = table,
            Key = new Dictionary<string, AttributeValue> { ["sku"] = plain["sku"] },
            ConsistentRead = true,
        });
        Ensure(
            Py.Equal((again.Item ?? []), plain),
            $"a plain GetItem by the same role must stay allowed and return {Py.Repr(plain)}; got {Py.Repr((again.Item ?? []))}");
    }

    /// <summary>
    /// (code, message) of the ClientError `fn` raises; a success raises AssertionError.
    /// </summary>
    private static async Task<(string, string)> Refusal<T>(Func<Task<T>> fn)
    {
        T answer;
        try
        {
            answer = await fn();
        }
        catch (AmazonServiceException exc)
        {
            return (exc.ErrorCode, exc.Message);
        }

        throw Fail($"the call was expected to be denied but succeeded: {Py.Repr(answer)}");
    }

    /// <summary>
    /// Call `fn` while `lagging(code, message)` says the refusal is the one a fresh role or policy gives
    /// before IAM has propagated it, backing off; bounded at `attempts`.
    /// </summary>
    private static async Task<T> OncePropagated<T>(Func<Task<T>> fn, string what, Func<string, string, bool> lagging, int attempts = 10)
    {
        var delay = 1.0;

        foreach (var attempt in Enumerable.Range(1, (attempts + 1) - 1))
        {
            try
            {
                return await fn();
            }
            catch (AmazonServiceException exc)
            {
                var pair = (exc.ErrorCode, exc.Message ?? "");

                if (!lagging(pair.ErrorCode, pair.Item2) || attempt == attempts)
                {
                    throw new FidelityAssertionException($"{what} failed with {Py.Repr(pair)}", exc);
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(delay));
            delay = Math.Min(delay * 2, 16.0);
        }

        throw Fail($"{what} never ran");
    }
}
