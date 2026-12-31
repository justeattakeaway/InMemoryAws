// Translated from behavioral/dynamodb__iam__sts/check_put_item_return_consumed_capacity_condition_deny_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbIamSts;

/// <summary>dynamodb__iam__sts.put-item-return-consumed-capacity-condition-deny-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutItemReturnConsumedCapacityConditionDenyRejected
{
    private const string PolicyName = "capacity-reporting-guard";
    private static readonly List<IamTag> Tags = [new IamTag { Key = "sim2real", Value = "return-consumed-capacity-condition" }];

    // Refusals a new role or its fresh session credentials give until they propagate.
    private static readonly (string, string, string) Propagating = ("AccessDenied", "AccessDeniedException", "UnrecognizedClientException");

    /// <summary>
    /// An identity-policy Deny on dynamodb:ReturnConsumedCapacity refuses only the PutItem that asks for
    /// TOTAL capacity and stores nothing; the same put without it, or with NONE, is written, and a GetItem
    /// asking for TOTAL is still served because the Deny names PutItem alone. Reference:
    /// https://docs.aws.amazon.com/service-authorization/latest/reference/list_amazondynamodb.html
    /// Reference:
    /// https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/specifying-conditions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb__iam__sts.put-item-return-consumed-capacity-condition-deny-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var iam = ctx.Iam;
        var sts = ctx.Sts;
        var table = FidelityContext.UniqueName("sim2real-xsvc-rcc-");
        var role = FidelityContext.UniqueName("sim2real-xsvc-rcc-role-");

        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            BillingMode = "PAY_PER_REQUEST",
            AttributeDefinitions = [new AttributeDefinition { AttributeName = "pk", AttributeType = "S" }],
            KeySchema = [new KeySchemaElement { AttributeName = "pk", KeyType = "HASH" }],
            Tags = DynamoTags(Tags),
        });
        ctx.OnCleanup(() => DeleteTable(ddb, table));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);
        var tableArn = (await ddb.DescribeTableAsync(new DescribeTableRequest { TableName = table })).Table.TableArn;

        JsonNode? trust = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{ctx.Account}:root" },
                ["Action"] = "sts:AssumeRole",
            }),
        };
        await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = role, AssumeRolePolicyDocument = Dumps(trust), Tags = Tags });
        ctx.OnCleanup(() => DeleteRole(iam, role));
        JsonNode? policy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(
                new JsonObject { ["Effect"] = "Allow", ["Action"] = new JsonArray("dynamodb:PutItem", "dynamodb:GetItem"), ["Resource"] = tableArn },
                new JsonObject
                {
                    ["Effect"] = "Deny",
                    ["Action"] = "dynamodb:PutItem",
                    ["Resource"] = tableArn,
                    ["Condition"] = new JsonObject
                    {
                        ["StringEquals"] = new JsonObject { ["dynamodb:ReturnConsumedCapacity"] = new JsonArray("TOTAL", "INDEXES") },
                    },
                }),
        };
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest { RoleName = role, PolicyName = PolicyName, PolicyDocument = Dumps(policy) });
        var roleArn = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = role })).Role.Arn;

        var assumed = await OnceGranted(
            () => sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = "capacity-guard" }),
            Remaining(ctx, 120.0),
            "AssumeRole on the new role");
        var creds = assumed.Credentials;
        var sessionArn = assumed.AssumedRoleUser.Arn;
        var guarded = ctx.DynamoClient(credentials: creds);

        async Task<Dictionary<string, AttributeValue>?> Stored(string pk)
        {
            return (await ddb.GetItemAsync(new GetItemRequest
            {
                TableName = table,
                Key = new Dictionary<string, AttributeValue> { ["pk"] = S(pk) },
                ConsistentRead = true,
            })).Item;
        }

        await OnceGranted(
            () => guarded.PutItemAsync(new PutItemRequest
            {
                TableName = table,
                Item = new Dictionary<string, AttributeValue> { ["pk"] = S("plain"), ["v"] = N("1") },
            }),
            Remaining(ctx, 150.0),
            "PutItem without ReturnConsumedCapacity");
        Ensure(
            Py.Equal(await Stored("plain"), new Dictionary<string, AttributeValue> { ["pk"] = S("plain"), ["v"] = N("1") }),
            $"the put without ReturnConsumedCapacity reads back as {Py.Repr(await Stored("plain"))}");

        var nonePut = await guarded.PutItemAsync(new PutItemRequest
        {
            TableName = table,
            Item = new Dictionary<string, AttributeValue> { ["pk"] = S("none"), ["v"] = N("2") },
            ReturnConsumedCapacity = "NONE",
        });
        Ensure(nonePut.ConsumedCapacity is null, $"a put asking for NONE returned ConsumedCapacity {Py.Repr(nonePut.ConsumedCapacity)}");
        Ensure(
            Py.Equal(await Stored("none"), new Dictionary<string, AttributeValue> { ["pk"] = S("none"), ["v"] = N("2") }),
            $"the put with ReturnConsumedCapacity NONE reads back as {Py.Repr(await Stored("none"))}");

        var (code, message) = await Refused(() => guarded.PutItemAsync(new PutItemRequest
        {
            TableName = table,
            Item = new Dictionary<string, AttributeValue> { ["pk"] = S("total"), ["v"] = N("3") },
            ReturnConsumedCapacity = "TOTAL",
        }));
        Ensure(
            code == "AccessDeniedException" && message.StartsWith("User: ", StringComparison.Ordinal) && message.Contains(" is not authorized to perform: dynamodb:PutItem on resource: ", StringComparison.Ordinal) && message.EndsWith(" with an explicit deny in an identity-based policy", StringComparison.Ordinal),
            $"the put asking for TOTAL gave {code} {Py.Repr(message.Replace(sessionArn, "<session>", StringComparison.Ordinal))}, expected AccessDeniedException with the explicit identity-policy deny message");
        Ensure((await Stored("total")) is null, $"the refused put was written anyway: {Py.Repr(await Stored("total"))}");

        var read = await guarded.GetItemAsync(new GetItemRequest
        {
            TableName = table,
            Key = new Dictionary<string, AttributeValue> { ["pk"] = S("plain") },
            ConsistentRead = true,
            ReturnConsumedCapacity = "TOTAL",
        });
        Ensure(
            Py.Equal((read.Item ?? []), new Dictionary<string, AttributeValue> { ["pk"] = S("plain"), ["v"] = N("1") }),
            $"GetItem asking for TOTAL returned {Py.Repr((read.Item ?? []))}");
        var consumed = read.ConsumedCapacity;
        Ensure(
            consumed.TableName == table && consumed.CapacityUnits == 1.0,
            $"a strongly consistent read of a small item reported {Py.Repr(consumed)}, expected 1.0 unit");

        var retried = await guarded.PutItemAsync(new PutItemRequest
        {
            TableName = table,
            Item = new Dictionary<string, AttributeValue> { ["pk"] = S("total"), ["v"] = N("3") },
            ReturnConsumedCapacity = "NONE",
        });
        Ensure(retried.ConsumedCapacity is null, $"the retried put asking for NONE returned {Py.Repr(retried.ConsumedCapacity)}");
        Ensure(
            Py.Equal(await Stored("total"), new Dictionary<string, AttributeValue> { ["pk"] = S("total"), ["v"] = N("3") }),
            $"the same put without the denied capacity request reads back as {Py.Repr(await Stored("total"))}");
    }

    /// <summary>
    /// cap_s, or less when the runner has less time left than that.
    /// </summary>
    private static double Remaining(FidelityContext ctx, double capS)
    {
        double? left = ctx.TimeLeftSeconds;
        return left is null ? capS : Math.Max(1.0, Math.Min(capS, left!.Value - 15.0));
    }

    /// <summary>
    /// (code, message) of the error fn raises; a success is an AssertionError naming the result.
    /// </summary>
    private static Task<(string Code, string Message)> Refused<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"the request was expected to be refused, yet it returned {Py.Repr(result)}");

    /// <summary>
    /// fn() repeated while a new role's grant propagates: up to 10 tries with backoff.
    /// </summary>
    private static async Task<T> OnceGranted<T>(Func<Task<T>> fn, double budgetS, string what)
    {
        var deadline = FidelityTime.Monotonic() + budgetS;
        var pause = 1.0;

        foreach (var attempt in Enumerable.Range(0, 10))
        {
            try
            {
                return await fn();
            }
            catch (AmazonServiceException exc)
            {
                var code = exc.ErrorCode;

                if (!new[] { Propagating.Item1, Propagating.Item2, Propagating.Item3 }.Contains(code) || attempt == 9)
                {
                    throw;
                }

                if (FidelityTime.Monotonic() + pause > deadline)
                {
                    throw Fail($"{what} was still refused with {code} after {budgetS:F0}s");
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(pause));
            pause = Math.Min(pause * 2, 20.0);
        }

        throw Fail($"{what} never went through");
    }

    private static async Task DeleteTable(AmazonDynamoDBClient ddb, string name)
    {
        try
        {
            await ddb.DeleteTableAsync(new DeleteTableRequest { TableName = name });
        }
        catch (AmazonServiceException exc)
        {
            if (exc.ErrorCode != "ResourceNotFoundException")
            {
                throw;
            }
        }

        await ddb.WaitForTableNotExists(name, delaySeconds: 2, maxAttempts: 120);
    }

    private static async Task DeleteRole(AmazonIdentityManagementServiceClient iam, string role)
    {
        foreach (var undo in new Func<Task>[]
        {
            async () => await iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = role, PolicyName = PolicyName }),
            async () => await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = role }),
        })
        {
            try
            {
                await undo();
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "NoSuchEntity")
                {
                    throw;
                }
            }
        }
    }
}
