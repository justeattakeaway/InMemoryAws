// Translated from behavioral/dynamodb__iam__sts/check_xsvc_dynamodb_2_leading_keys_principal_tag_variable_cross_tenant_denied.py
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
using DynamoTag = Amazon.DynamoDBv2.Model.Tag;
using IamTag = Amazon.IdentityManagement.Model.Tag;
using StsTag = Amazon.SecurityToken.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbIamSts;

/// <summary>dynamodb__iam__sts.xsvc-dynamodb-2-leading-keys-principal-tag-variable-cross-tenant-denied</summary>
[Category("AwsEvaluationSuite")]
public sealed class XsvcDynamodb2LeadingKeysPrincipalTagVariableCrossTenantDenied
{
    private const string Check = "xsvc-dynamodb-2-leading-keys-principal-tag-variable-cross-tenant-denied";

    private const string ErrAccessDenied = "AccessDeniedException";
    // With no session policy, the refusal is attributed to the
    // identity policy whose LeadingKeys condition did not match.
    private const string IdentityAttribution = "no identity-based policy allows";

    private const string Tenant1 = "tenant-one";
    private const string Tenant2 = "tenant-two";

    // ===== helpers =====
    private const string Prefix = "sim2real-xsvc-";

    /// <summary>
    /// ONE role whose policy restricts dynamodb:LeadingKeys to "${aws:PrincipalTag/tenant}" lets a session
    /// tagged with a tenant read and write only that tenant's partition (AccessDeniedException on the
    /// other's), and denies an untagged session of the same role both.
    /// </summary>
    [Test]
    [DisplayName("dynamodb__iam__sts.xsvc-dynamodb-2-leading-keys-principal-tag-variable-cross-tenant-denied")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var iam = ctx.Iam;
        var caller = await ctx.Sts.GetCallerIdentityAsync(new GetCallerIdentityRequest());
        var partition = caller.Arn.Split(":").ToList()[1];
        var account = caller.Account;

        var table = FidelityContext.UniqueName($"{Prefix}pt-");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            KeySchema = 
            [
                new KeySchemaElement { AttributeName = "pk", KeyType = "HASH" },
                new KeySchemaElement { AttributeName = "sk", KeyType = "RANGE" },
            ],
            AttributeDefinitions = 
            [
                new AttributeDefinition { AttributeName = "pk", AttributeType = "S" },
                new AttributeDefinition { AttributeName = "sk", AttributeType = "S" },
            ],
            BillingMode = "PAY_PER_REQUEST",
            Tags = [new DynamoTag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(() => DeleteTable(ddb, table));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 60);
        var tableArn = (await ddb.DescribeTableAsync(new DescribeTableRequest { TableName = table })).Table.TableArn;

        foreach (var tenant in new[] { Tenant1, Tenant2 })
        {
            await ddb.PutItemAsync(new PutItemRequest
            {
                TableName = table,
                Item = new Dictionary<string, AttributeValue>(Key(tenant, "seed")) { ["v"] = S(tenant) },
            });
        }

        var role = FidelityContext.UniqueName($"{Prefix}pt-");
        JsonNode? trust = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:{partition}:iam::{account}:root" },
                ["Action"] = new JsonArray("sts:AssumeRole", "sts:TagSession"),
            }),
        };
        var roleArn = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = role,
            AssumeRolePolicyDocument = Dumps(trust),
            Path = "/",
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Role.Arn;
        ctx.OnCleanup(() => DeleteRole(iam, role));
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = role,
            PolicyName = "own-tenant",
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Action"] = new JsonArray("dynamodb:GetItem", "dynamodb:PutItem", "dynamodb:Query"),
                    ["Resource"] = tableArn,
                    ["Condition"] = new JsonObject
                    {
                        ["ForAllValues:StringEquals"] = new JsonObject
                        {
                            ["dynamodb:LeadingKeys"] = new JsonArray((JsonNode?)"${aws:PrincipalTag/tenant}"),
                        },
                    },
                }),
            }),
        });

        async Task<Dictionary<string, AttributeValue>?> AdminGet(string pk, string sk)
        {
            return (await ddb.GetItemAsync(new GetItemRequest { TableName = table, Key = Key(pk, sk), ConsistentRead = true })).Item;
        }

        async Task AssertDenied<T>(string op, Func<Task<T>> fn, string principal, string action)
        {
            var (code, msg) = await Denied(fn);
            Ensure(code == ErrAccessDenied, $"{op}: expected {Py.Repr(ErrAccessDenied)}, got {Py.Repr(code)} ({Py.Repr(msg)})");
            Ensure(
                msg.Contains(IdentityAttribution, StringComparison.Ordinal),
                $"{op}: denial should be attributed to the identity policy, got {Py.Repr(msg)}");
            var expectedMsg = $"User: {principal} is not authorized to perform: dynamodb:{action} on resource: {tableArn} because {IdentityAttribution} the dynamodb:{action} action";
            Ensure(msg == expectedMsg, $"{op}: expected {Py.Repr(expectedMsg)}, got {Py.Repr(msg)}");
        }

        var sessions = new Dictionary<string, (AmazonDynamoDBClient, string)>
        {
            [Tenant1] = await TaggedClient(ctx, roleArn, Tenant1),
            [Tenant2] = await TaggedClient(ctx, roleArn, Tenant2),
        };

        foreach (var (me, other) in new[] { (Tenant1, Tenant2), (Tenant2, Tenant1) })
        {
            var (s, principal) = sessions[me];
            // Positive control: own partition, with the bounded retry at first use of the policy.
            var got = await RetryDenied(
                () => s.GetItemAsync(new GetItemRequest { TableName = table, Key = Key(me, "seed"), ConsistentRead = true }),
                description: $"GetItem by the {me} session on its own partition");
            Ensure(Py.Equal((got.Item ?? []).GetValueOrDefault("v"), S(me)), $"{me}: own read returned {Py.Repr((got.Item ?? []))}");
            await s.PutItemAsync(new PutItemRequest
            {
                TableName = table,
                Item = new Dictionary<string, AttributeValue>(Key(me, "own")) { ["v"] = S(me) },
            });
            Ensure(
                Py.Equal(await AdminGet(me, "own"), new Dictionary<string, AttributeValue>(Key(me, "own")) { ["v"] = S(me) }),
                $"{me}: own-partition PutItem did not land: {Py.Repr(await AdminGet(me, "own"))}");
            var q = await s.QueryAsync(new QueryRequest
            {
                TableName = table,
                KeyConditionExpression = "pk = :p",
                ExpressionAttributeValues = new Dictionary<string, AttributeValue> { [":p"] = S(me) },
                ConsistentRead = true,
            });
            Ensure(
                ((q.Items ?? []).Select(i => i["sk"].S)).Order(StringComparer.Ordinal).ToList().SequenceEqual(["own", "seed"]),
                $"{me}: own-partition Query returned {Py.Repr((q.Items ?? []))}");
            // The other tenant's partition: read, write and query all refused, write absent.
            await AssertDenied(
                $"GetItem({me} -> {other})",
                () => s.GetItemAsync(new GetItemRequest { TableName = table, Key = Key(other, "seed") }),
                principal,
                "GetItem");
            await AssertDenied(
                $"PutItem({me} -> {other})",
                () => s.PutItemAsync(new PutItemRequest
                {
                    TableName = table,
                    Item = new Dictionary<string, AttributeValue>(Key(other, $"from-{me}")) { ["v"] = S(me) },
                }),
                principal,
                "PutItem");
            Ensure(
                (await AdminGet(other, $"from-{me}")) is null,
                $"{me}: denied cross-tenant PutItem still wrote {Py.Repr(await AdminGet(other, $"from-{me}"))}");
            await AssertDenied(
                $"Query({me} -> {other})",
                () => s.QueryAsync(new QueryRequest
                {
                    TableName = table,
                    KeyConditionExpression = "pk = :p",
                    ExpressionAttributeValues = new Dictionary<string, AttributeValue> { [":p"] = S(other) },
                }),
                principal,
                "Query");
        }

        // An untagged session of the SAME role: the variable resolves to nothing, so nothing matches.
        var (untagged, untaggedPrincipal) = await TaggedClient(ctx, roleArn, null);

        foreach (var tenant in new[] { Tenant1, Tenant2 })
        {
            await AssertDenied(
                $"GetItem(untagged -> {tenant})",
                () => untagged.GetItemAsync(new GetItemRequest { TableName = table, Key = Key(tenant, "seed") }),
                untaggedPrincipal,
                "GetItem");
        }
    }

    /// <summary>
    /// Call fn(); return (code, message) of the ClientError it raises. A call that SUCCEEDS is the
    /// strongest signal this check exists for (an over-permissive target), so it raises rather than
    /// returning a falsy sentinel that reads like a code mismatch.
    /// </summary>
    private static Task<(string Code, string Message)> Denied<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"call was expected to be DENIED but succeeded: {Py.Repr(result)}");

    /// <summary>
    /// Retry fn() while it raises AccessDenied* -- IAM role/policy propagation exposes no condition to
    /// poll, so the bounded retry at first use IS the wait.
    /// </summary>
    private static async Task<T> RetryDenied<T>(Func<Task<T>> fn, double timeoutS = 90.0, double intervalS = 3.0, string description = "call")
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;

        while (true)
        {
            try
            {
                return await fn();
            }
            catch (AmazonServiceException exc)
            {
                var code = exc.ErrorCode;

                if (!code.StartsWith("AccessDenied", StringComparison.Ordinal) || FidelityTime.Monotonic() >= deadline)
                {
                    throw new FidelityAssertionException(
                        $"{description} still failing with {Py.Repr(code)} after {timeoutS}s: {Py.Repr(exc.Message)}",
                        exc);
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
        }
    }

    private static async Task DeleteRole(AmazonIdentityManagementServiceClient iam, string roleName)
    {
        try
        {
            foreach (var pname in ((await iam.ListRolePoliciesAsync(new ListRolePoliciesRequest { RoleName = roleName })).PolicyNames ?? []))
            {
                await iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = roleName, PolicyName = pname });
            }
        }
        catch (AmazonServiceException exc)
        {
            if (exc.ErrorCode != "NoSuchEntity")
            {
                throw;
            }
        }

        await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName });
    }

    private static async Task DeleteTable(AmazonDynamoDBClient ddb, string table)
    {
        var deadline = FidelityTime.Monotonic() + 180;

        while (true)
        {
            try
            {
                await ddb.DeleteTableAsync(new DeleteTableRequest { TableName = table });
                return;
            }
            catch (AmazonServiceException exc)
            {
                var code = exc.ErrorCode;

                if (code == "ResourceNotFoundException")
                {
                    return;
                }

                if (code != "ResourceInUseException" || FidelityTime.Monotonic() >= deadline)
                {
                    throw;
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(5));
        }
    }

    /// <summary>
    /// A DynamoDB client for a fresh session of `role_arn`, and the session's principal ARN.
    /// </summary>
    private static async Task<(AmazonDynamoDBClient, string)> TaggedClient(FidelityContext ctx, string roleArn, string? tenant)
    {
        var sts = ctx.Sts;
        var kw = !string.IsNullOrEmpty(tenant) ? new AssumeRoleRequest
        {
            Tags = [new StsTag { Key = "tenant", Value = tenant }],
        } : new AssumeRoleRequest();

        var assumed = await RetryDenied(
            () => sts.AssumeRoleAsync(
                With(kw, r =>
                {
                    r.RoleArn = roleArn;
                    r.RoleSessionName = Py.Head(FidelityContext.UniqueName("sim2real-pt-"), 64);
                    r.DurationSeconds = 3600;
                })),
            description: "sts:AssumeRole (+TagSession) on the freshly created role");
        var creds = assumed.Credentials;
        var client = ctx.DynamoClient(credentials: creds);
        return (client, assumed.AssumedRoleUser.Arn);
    }

    private static Dictionary<string, AttributeValue> Key(string pk, string sk)
    {
        return new Dictionary<string, AttributeValue> { ["pk"] = S(pk), ["sk"] = S(sk) };
    }
}
