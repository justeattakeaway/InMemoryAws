// Translated from behavioral/dynamodb__iam__sts/check_resource_tag_condition_admits_only_the_matching_table_put_denied.py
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

/// <summary>dynamodb__iam__sts.resource-tag-condition-admits-only-the-matching-table-put-denied</summary>
[Category("AwsEvaluationSuite")]
public sealed class ResourceTagConditionAdmitsOnlyTheMatchingTablePutDenied
{
    private const string PolicyName = "tier-scoped-writer";
    private const string Tier = "tier";

    // Refusals a new role or its fresh session credentials give until they propagate.
    private static readonly (string, string, string) Propagating = ("AccessDenied", "AccessDeniedException", "UnrecognizedClientException");

    /// <summary>
    /// A PutItem grant on three tables conditioned on aws:ResourceTag writes only to the table whose tag
    /// carries the granted value; a table tagged with another value and one without the tag key are each
    /// refused with no identity-based policy allowing PutItem, and nothing is written there. Reference:
    /// https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/attribute-based-access-control.html
    /// Reference:
    /// https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/abac-implementation-ddb-tables.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb__iam__sts.resource-tag-condition-admits-only-the-matching-table-put-denied")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var iam = ctx.Iam;
        var sts = ctx.Sts;
        var admitted = FidelityContext.UniqueName("sim2real-xsvc-abac-in-");
        var otherTier = FidelityContext.UniqueName("sim2real-xsvc-abac-alt-");
        var untiered = FidelityContext.UniqueName("sim2real-xsvc-abac-none-");
        var role = FidelityContext.UniqueName("sim2real-xsvc-abac-role-");

        var ownerTag = new IamTag { Key = "sim2real", Value = "resource-tag-condition" };
        var arns = new Dictionary<string, string>();

        foreach (var (name, extra) in new[]
        {
            (admitted, new List<IamTag> { new IamTag { Key = Tier, Value = "ledger" } }),
            (otherTier, new List<IamTag> { new IamTag { Key = Tier, Value = "archive" } }),
            (untiered, new List<IamTag>()),
        })
        {
            await ddb.CreateTableAsync(new CreateTableRequest
            {
                TableName = name,
                BillingMode = "PAY_PER_REQUEST",
                AttributeDefinitions = [new AttributeDefinition { AttributeName = "pk", AttributeType = "S" }],
                KeySchema = [new KeySchemaElement { AttributeName = "pk", KeyType = "HASH" }],
                Tags = DynamoTags([ownerTag, .. extra]),
            });
            ctx.OnCleanup(() => DeleteTable(ddb, name));
        }

        foreach (var name in new[] { admitted, otherTier, untiered })
        {
            await ddb.WaitForTableExists(name, delaySeconds: 2, maxAttempts: 90);
            arns[name] = (await ddb.DescribeTableAsync(new DescribeTableRequest { TableName = name })).Table.TableArn;
        }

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
        await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = role, AssumeRolePolicyDocument = Dumps(trust), Tags = [ownerTag] });
        ctx.OnCleanup(() => DeleteRole(iam, role));
        JsonNode? policy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Action"] = "dynamodb:PutItem",
                ["Resource"] = ToJson(arns.Values.Order(StringComparer.Ordinal)),
                ["Condition"] = new JsonObject { ["StringEquals"] = new JsonObject { [$"aws:ResourceTag/{Tier}"] = "ledger" } },
            }),
        };
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest { RoleName = role, PolicyName = PolicyName, PolicyDocument = Dumps(policy) });
        var roleArn = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = role })).Role.Arn;

        var assumed = await UntilAllowed(
            () => sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = "tier-writer" }),
            Remaining(ctx, 120.0),
            "AssumeRole on the new role");
        var creds = assumed.Credentials;
        var sessionArn = assumed.AssumedRoleUser.Arn;
        var writer = ctx.DynamoClient(credentials: creds);

        async Task<PutItemResponse> Put(string table, string pk)
        {
            return await writer.PutItemAsync(new PutItemRequest
            {
                TableName = table,
                Item = new Dictionary<string, AttributeValue> { ["pk"] = S(pk), ["by"] = S("writer") },
            });
        }

        async Task<Dictionary<string, AttributeValue>?> Stored(string table, string pk)
        {
            return (await ddb.GetItemAsync(new GetItemRequest
            {
                TableName = table,
                Key = new Dictionary<string, AttributeValue> { ["pk"] = S(pk) },
                ConsistentRead = true,
            })).Item;
        }

        await UntilAllowed(() => Put(admitted, "first"), Remaining(ctx, 150.0), "PutItem to the table tagged with the granted tier");
        Ensure(
            Py.Equal(await Stored(admitted, "first"), new Dictionary<string, AttributeValue> { ["pk"] = S("first"), ["by"] = S("writer") }),
            $"the admitted put reads back as {Py.Repr(await Stored(admitted, "first"))}");

        foreach (var (table, what) in new[] { (otherTier, "the table tagged with another tier"), (untiered, "the table without a tier tag") })
        {
            var (code, message) = await Refused(() => Put(table, "first"));
            Ensure(
                code == "AccessDeniedException" && message.StartsWith("User: ", StringComparison.Ordinal) && message.Contains(" is not authorized to perform: dynamodb:PutItem on resource: ", StringComparison.Ordinal) && message.EndsWith(" because no identity-based policy allows the dynamodb:PutItem action", StringComparison.Ordinal),
                $"the put to {what} gave {code} {Py.Repr(message.Replace(sessionArn, "<session>", StringComparison.Ordinal))}, expected AccessDeniedException naming no identity-based policy allowing PutItem");
            Ensure((await Stored(table, "first")) is null, $"the refused put to {what} was written anyway: {Py.Repr(await Stored(table, "first"))}");
        }

        var again = await Put(admitted, "second");
        Ensure((int)again.HttpStatusCode == 200, $"a second put to the admitted table answered {Py.Repr(again.ResponseMetadata)}");
        Ensure(
            Py.Equal(await Stored(admitted, "second"), new Dictionary<string, AttributeValue> { ["pk"] = S("second"), ["by"] = S("writer") }),
            $"the second admitted put reads back as {Py.Repr(await Stored(admitted, "second"))}");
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
    private static async Task<T> UntilAllowed<T>(Func<Task<T>> fn, double budgetS, string what)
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

    /// <summary>
    /// Start the delete; nothing else the check made depends on the table being gone.
    /// </summary>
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
