// Translated from behavioral/dynamodb__iam__sts/check_xsvc_dynamodb_2_explicit_deny_beats_identity_and_resource_policy_allow.py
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

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbIamSts;

/// <summary>dynamodb__iam__sts.xsvc-dynamodb-2-explicit-deny-beats-identity-and-resource-policy-allow</summary>
[Category("AwsEvaluationSuite")]
public sealed class XsvcDynamodb2ExplicitDenyBeatsIdentityAndResourcePolicyAllow
{
    private const string Check = "xsvc-dynamodb-2-explicit-deny-beats-identity-and-resource-policy-allow";

    private const string ErrAccessDenied = "AccessDeniedException";
    // AWS names the deciding layer in the message, the only thing that separates an EXPLICIT deny
    // from an implicit one.
    private const string ExplicitAttribution = "with an explicit deny in a session policy";
    private const string ImplicitAttribution = "no identity-based policy allows";

    // A table resource policy is eventually consistent and exposes no "effective" condition; it can
    // take minutes to apply, and the check fails if it never takes effect within this bound.
    private const double RpBudgetS = 240;

    private const string Prefix = "sim2real-xsvc-";

    /// <summary>
    /// An explicit session-policy Deny beats both an identity-policy and a resource-policy Allow. GetItem
    /// is refused as an explicit deny for both roles after implicit-deny and Allow controls, while PutItem
    /// in the same denying session still succeeds.
    /// </summary>
    [Test]
    [DisplayName("dynamodb__iam__sts.xsvc-dynamodb-2-explicit-deny-beats-identity-and-resource-policy-allow")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var iam = ctx.Iam;
        var caller = await ctx.Sts.GetCallerIdentityAsync(new GetCallerIdentityRequest());
        var partition = caller.Arn.Split(":").ToList()[1];
        var account = caller.Account;

        var table = FidelityContext.UniqueName($"{Prefix}dn-");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            KeySchema = [new KeySchemaElement { AttributeName = "pk", KeyType = "HASH" }],
            AttributeDefinitions = [new AttributeDefinition { AttributeName = "pk", AttributeType = "S" }],
            BillingMode = "PAY_PER_REQUEST",
            Tags = [new DynamoTag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(() => DeleteTable(ddb, table));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 60);
        var tableArn = (await ddb.DescribeTableAsync(new DescribeTableRequest { TableName = table })).Table.TableArn;
        await ddb.PutItemAsync(new PutItemRequest
        {
            TableName = table,
            Item = new Dictionary<string, AttributeValue>(Key("seed")) { ["v"] = S("seed") },
        });

        var trust = Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:{partition}:iam::{account}:root" },
                ["Action"] = "sts:AssumeRole",
            }),
        });
        // Role A: granted by its IDENTITY policy.
        var roleA = FidelityContext.UniqueName($"{Prefix}dn-a-");
        var arnA = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleA,
            AssumeRolePolicyDocument = trust,
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Role.Arn;
        ctx.OnCleanup(() => DeleteRole(iam, roleA));
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = roleA,
            PolicyName = "table-rw",
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Action"] = new JsonArray("dynamodb:GetItem", "dynamodb:PutItem"),
                    ["Resource"] = tableArn,
                }),
            }),
        });
        // Role B: NO identity policy at all -- its only possible grant is the table resource policy.
        var roleB = FidelityContext.UniqueName($"{Prefix}dn-b-");
        var arnB = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleB,
            AssumeRolePolicyDocument = trust,
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Role.Arn;
        ctx.OnCleanup(() => DeleteRole(iam, roleB));

        // --- Control 1: B has no grant of its own, so it is IMPLICITLY denied ---------------------
        var (bPlain, bPrincipal) = await SessionClient(ctx, arnB);
        var (code, msg) = await Denied(() => bPlain.GetItemAsync(new GetItemRequest { TableName = table, Key = Key("seed") }));
        Ensure(code == ErrAccessDenied, $"B before the resource policy: got {Py.Repr(code)} ({Py.Repr(msg)})");
        var expectedMsg = $"User: {bPrincipal} is not authorized to perform: dynamodb:GetItem on resource: {tableArn} because {ImplicitAttribution} the dynamodb:GetItem action";
        Ensure(msg == expectedMsg, $"B before the resource policy: expected {Py.Repr(expectedMsg)}, got {Py.Repr(msg)}");
        Ensure(
            msg.Contains(ImplicitAttribution, StringComparison.Ordinal) && !msg.Contains("explicit deny", StringComparison.Ordinal),
            $"B's refusal before the resource policy should be an implicit deny, got {Py.Repr(msg)}");

        // --- Control 2: the table resource policy alone admits B ----------------------------------
        JsonNode? rp = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Sid"] = "AllowBothRoles",
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = new JsonArray(arnA, arnB) },
                ["Action"] = new JsonArray("dynamodb:GetItem", "dynamodb:PutItem"),
                ["Resource"] = tableArn,
            }),
        };
        var deadline = FidelityTime.Monotonic() + BudgetS(ctx, 90.0);

        while (true)
        {
            try
            {
                await ddb.PutResourcePolicyAsync(new PutResourcePolicyRequest { ResourceArn = tableArn, Policy = Dumps(rp) });
                break;
            }
            catch (AmazonServiceException exc)
            {
                // A just-created role can be rejected as an invalid principal until IAM converges.
                if (exc.ErrorCode != "ValidationException" || FidelityTime.Monotonic() >= deadline)
                {
                    throw;
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(5));
        }

        ctx.OnCleanup(() => DropResourcePolicy(ddb, tableArn));
        var got = await RetryDenied(
            () => bPlain.GetItemAsync(new GetItemRequest { TableName = table, Key = Key("seed"), ConsistentRead = true }),
            RpBudgetS,
            intervalS: 5.0,
            description: "GetItem by role B through the table resource policy");
        Ensure(
            Py.Equal((got.Item ?? []), new Dictionary<string, AttributeValue>(Key("seed")) { ["v"] = S("seed") }),
            $"B's resource-policy read returned {Py.Repr((got.Item ?? []))}");

        JsonNode? allowOnly = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Action"] = new JsonArray("dynamodb:GetItem", "dynamodb:PutItem"),
                ["Resource"] = tableArn,
            }),
        };
        JsonNode? withDeny = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = JsonList([
                .. allowOnly!["Statement"]!.AsArray(),
                new JsonObject { ["Effect"] = "Deny", ["Action"] = "dynamodb:GetItem", ["Resource"] = tableArn },
            ]),
        };

        foreach (var (label, roleArn) in new[] { ("A(identity Allow)", arnA), ("B(resource-policy Allow only)", arnB) })
        {
            // --- Control 3: an Allow-only session policy admits GetItem for this role -------------
            var (allowed, _) = await SessionClient(ctx, roleArn, allowOnly?.DeepClone());
            got = await RetryDenied(
                () => allowed.GetItemAsync(new GetItemRequest { TableName = table, Key = Key("seed"), ConsistentRead = true }),
                BudgetS(ctx, 90.0),
                description: $"GetItem by {label} under an Allow-only session policy");
            Ensure(Py.Equal((got.Item ?? []).GetValueOrDefault("v"), S("seed")), $"{label}: got {Py.Repr((got.Item ?? []))}");

            // --- The one broken thing: the same session policy plus an explicit Deny --------------
            var (denying, denyingPrincipal) = await SessionClient(ctx, roleArn, withDeny?.DeepClone());
            (code, msg) = await Denied(() => denying.GetItemAsync(new GetItemRequest { TableName = table, Key = Key("seed") }));
            Ensure(code == ErrAccessDenied, $"{label}: explicit Deny should give {Py.Repr(ErrAccessDenied)}, got {Py.Repr(code)} ({Py.Repr(msg)})");
            expectedMsg = $"User: {denyingPrincipal} is not authorized to perform: dynamodb:GetItem on resource: {tableArn} {ExplicitAttribution}";
            Ensure(msg == expectedMsg, $"{label}: expected {Py.Repr(expectedMsg)}, got {Py.Repr(msg)}");
            Ensure(
                msg.Contains(ExplicitAttribution, StringComparison.Ordinal),
                $"{label}: the denial should be attributed to the explicit deny (substring {Py.Repr(ExplicitAttribution)}), got {Py.Repr(msg)}");
            // Positive control in the SAME denying session: the Deny names only GetItem.
            var marker = $"written-by-{label[0].ToString()}";
            await denying.PutItemAsync(new PutItemRequest
            {
                TableName = table,
                Item = new Dictionary<string, AttributeValue>(Key(marker)) { ["v"] = S(marker) },
            });
            var stored = ((await ddb.GetItemAsync(new GetItemRequest { TableName = table, Key = Key(marker), ConsistentRead = true })).Item ?? []);
            Ensure(
                Py.Equal(stored, new Dictionary<string, AttributeValue>(Key(marker)) { ["v"] = S(marker) }),
                $"{label}: PutItem in the denying session did not land: {Py.Repr(stored)}");
        }

        // --- invariant: the denied reads disturbed nothing ----------------------------------------
        var seed = ((await ddb.GetItemAsync(new GetItemRequest { TableName = table, Key = Key("seed"), ConsistentRead = true })).Item ?? []);
        Ensure(Py.Equal(seed, new Dictionary<string, AttributeValue>(Key("seed")) { ["v"] = S("seed") }), $"seed item changed: {Py.Repr(seed)}");
    }

    /// <summary>
    /// A poll's timeout: cap_s, bounded by the runner's remaining time less 5 s so the poll fails with its
    /// own message.
    /// </summary>
    private static double BudgetS(FidelityContext ctx, double capS)
    {
        double? left = ctx.TimeLeftSeconds;
        return left is null ? capS : Math.Max(1.0, Math.Min(capS, left!.Value - 5.0));
    }

    /// <summary>
    /// Call fn(); return (code, message) of the ClientError it raises; raise if it succeeds.
    /// </summary>
    private static Task<(string Code, string Message)> Denied<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"call was expected to be DENIED but succeeded: {Py.Repr(result)}");

    /// <summary>
    /// Retry fn() while it raises AccessDenied* (IAM/resource-policy propagation) -- bounded.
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
        // A table that just had its resource policy deleted is briefly ResourceInUse (measured).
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

    private static async Task DropResourcePolicy(AmazonDynamoDBClient ddb, string arn)
    {
        try
        {
            await ddb.DeleteResourcePolicyAsync(new DeleteResourcePolicyRequest { ResourceArn = arn });
        }
        catch (AmazonServiceException exc)
        {
            if (exc.ErrorCode != "PolicyNotFoundException")
            {
                throw;
            }
        }
    }

    /// <summary>
    /// A DynamoDB client for a fresh session of `role_arn`, and the session's principal ARN.
    /// </summary>
    private static async Task<(AmazonDynamoDBClient, string)> SessionClient(FidelityContext ctx, string roleArn, JsonNode? sessionPolicy = null)
    {
        var sts = ctx.Sts;
        var kw = Truthy(sessionPolicy) ? new AssumeRoleRequest { Policy = Dumps(sessionPolicy) } : new AssumeRoleRequest();

        var assumed = await RetryDenied(
            () => sts.AssumeRoleAsync(
                With(kw, r =>
                {
                    r.RoleArn = roleArn;
                    r.RoleSessionName = Py.Head(FidelityContext.UniqueName("sim2real-dn-"), 64);
                    r.DurationSeconds = 3600;
                })),
            BudgetS(ctx, 90.0),
            description: "sts:AssumeRole on the freshly created role");
        var creds = assumed.Credentials;
        var client = ctx.DynamoClient(credentials: creds);
        return (client, assumed.AssumedRoleUser.Arn);
    }

    private static Dictionary<string, AttributeValue> Key(string pk)
    {
        return new Dictionary<string, AttributeValue> { ["pk"] = S(pk) };
    }
}
