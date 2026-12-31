// Translated from behavioral/dynamodb/check_e2e_resource_policy_grant_revoke_access_flow.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.DynamoDBv2;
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

/// <summary>dynamodb.e2e-resource-policy-grant-revoke-access-flow</summary>
[Category("AwsEvaluationSuite")]
public sealed class E2eResourcePolicyGrantRevokeAccessFlow
{
    private const string Check = "e2e-resource-policy-grant-revoke-access-flow";

    /// <summary>
    /// A role with no identity-based policy is denied GetItem; a PutResourcePolicy grant lets it read the
    /// item, and DeleteResourcePolicy revokes it with the same denial message, while the table owner can
    /// still read the unchanged item afterwards.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.e2e-resource-policy-grant-revoke-access-flow")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);

        var ddb = ctx.Dynamo;
        var iam = ctx.Iam;
        var sts = ctx.Sts;
        var accountId = (await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;

        var tableName = FidelityContext.UniqueName("sim2real-behav-rbp2-");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = tableName,
            KeySchema = [new KeySchemaElement { AttributeName = "pk", KeyType = "HASH" }],
            AttributeDefinitions = [new AttributeDefinition { AttributeName = "pk", AttributeType = "S" }],
            BillingMode = "PAY_PER_REQUEST",
            Tags = [new DynamoTag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(() => ddb.DeleteTableAsync(new DeleteTableRequest { TableName = tableName }));
        await ddb.WaitForTableExists(tableName, delaySeconds: 2, maxAttempts: 250);
        var tableArn = (await ddb.DescribeTableAsync(new DescribeTableRequest { TableName = tableName })).Table.TableArn;

        var key = new Dictionary<string, AttributeValue> { ["pk"] = S("grant-revoke-item") };
        await ddb.PutItemAsync(new PutItemRequest
        {
            TableName = tableName,
            Item = new Dictionary<string, AttributeValue> { ["pk"] = S("grant-revoke-item"), ["val"] = S("secret") },
        });

        var roleName = FidelityContext.UniqueName("sim2real-behav-rbp2-role-");
        JsonNode? trustPolicy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{accountId}:root" },
                ["Action"] = "sts:AssumeRole",
            }),
        };
        var roleArn = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            AssumeRolePolicyDocument = Dumps(trustPolicy),
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Role.Arn;
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName }));

        async Task<AmazonDynamoDBClient> AssumeRoleClient()
        {
            var deadline = FidelityTime.Monotonic() + 60.0;
            Exception? lastErr = null;

            while (FidelityTime.Monotonic() < deadline)
            {
                try
                {
                    var creds = (await sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = "sim2real-behav-rbp2" })).Credentials;
                    return ctx.DynamoClient(credentials: creds);
                }
                catch (Exception err)
                {
                    lastErr = err;
                    await FidelityTime.Delay(TimeSpan.FromSeconds(3.0));
                }
            }

            throw Fail($"could not assume freshly-created role in time: {lastErr?.Message}");
        }

        async Task<(string? Code, object? Result)> GetViaRole(AmazonDynamoDBClient roleDdb)
        {
            try
            {
                var resp = await roleDdb.GetItemAsync(new GetItemRequest { TableName = tableName, Key = key, ConsistentRead = true });
                return (null, resp);
            }
            catch (AmazonServiceException err)
            {
                return (err.ErrorCode, err.Message);
            }
        }

        // Retry the transient invalid-principal ValidationException while a new role propagates.
        async Task PutResourcePolicyWithRetry(JsonNode? policyDoc)
        {
            var deadline = FidelityTime.Monotonic() + 60.0;
            AmazonServiceException? lastErr = null;

            while (FidelityTime.Monotonic() < deadline)
            {
                try
                {
                    await ddb.PutResourcePolicyAsync(new PutResourcePolicyRequest { ResourceArn = tableArn, Policy = Dumps(policyDoc) });
                    return;
                }
                catch (AmazonServiceException err)
                {
                    var code = err.ErrorCode;
                    var msg = err.Message;

                    if (code == "ValidationException" && msg.ToLowerInvariant().Contains("principal", StringComparison.Ordinal))
                    {
                        lastErr = err;
                        await FidelityTime.Delay(TimeSpan.FromSeconds(3.0));
                        continue;
                    }

                    throw;
                }
            }

            throw Fail($"principal never became resolvable in time: {lastErr?.Message}");
        }

        var roleDdb = await AssumeRoleClient();

        var (preGrantCode, preGrantMessage) = await GetViaRole(roleDdb);
        Ensure(preGrantCode == "AccessDeniedException", $"expected AccessDeniedException before any grant, saw {Py.Repr(preGrantCode)}");
        var sessionArn = $"arn:aws:sts::{accountId}:assumed-role/{roleName}/sim2real-behav-rbp2";
        var expectedDenial = $"User: {sessionArn} is not authorized to perform: dynamodb:GetItem on resource: {tableArn} because no identity-based policy allows the dynamodb:GetItem action";
        Ensure(Py.Equal(preGrantMessage, expectedDenial), $"expected the denial message {Py.Repr(expectedDenial)}, got {Py.Repr(preGrantMessage)}");

        JsonNode? allowPolicy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Sid"] = "AllowRoleGetItem",
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = roleArn },
                ["Action"] = "dynamodb:GetItem",
                ["Resource"] = tableArn,
            }),
        };
        await PutResourcePolicyWithRetry(allowPolicy?.DeepClone());
        var policyAttached = true;
        ctx.OnCleanup(
            async () =>
            {
                if (policyAttached)
                {
                    await ddb.DeleteResourcePolicyAsync(new DeleteResourcePolicyRequest { ResourceArn = tableArn });
                }
            });

        // PutResourcePolicy is eventually consistent: poll until the grant is enforced.
        Dictionary<string, AttributeValue>? grantedItem = null;
        var deadline = FidelityTime.Monotonic() + 120.0;

        while (FidelityTime.Monotonic() < deadline)
        {
            var (code, resp) = await GetViaRole(roleDdb);

            if (code is null)
            {
                grantedItem = (((GetItemResponse)resp!).Item ?? []);
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(5.0));
        }

        Ensure(grantedItem is not null, "resource-policy Allow(GetItem) never took effect on the role");
        Ensure(
            grantedItem!.GetValueOrDefault("val")?.S == "secret",
            $"expected item value 'secret' via the newly-granted role, got {Py.Repr(grantedItem)}");

        await ddb.DeleteResourcePolicyAsync(new DeleteResourcePolicyRequest { ResourceArn = tableArn });
        policyAttached = false;

        // Revocation is eventually consistent too: poll until GetItem is denied again.
        string? revokedCode = "not-yet-tried";
        object? revokedMessage = null;
        deadline = FidelityTime.Monotonic() + 300.0;

        while (FidelityTime.Monotonic() < deadline)
        {
            (revokedCode, revokedMessage) = await GetViaRole(roleDdb);

            if (revokedCode == "AccessDeniedException")
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        Ensure(revokedCode == "AccessDeniedException", $"expected access to be revoked after DeleteResourcePolicy, saw {Py.Repr(revokedCode)}");
        var expectedRevoked = expectedDenial;
        Ensure(
            Py.Equal(revokedMessage, expectedRevoked),
            $"expected the denial message {Py.Repr(expectedRevoked)} after revocation, got {Py.Repr(revokedMessage)}");

        // Positive control: the owner's credentials are unaffected by the resource policy.
        var ownerResp = await ddb.GetItemAsync(new GetItemRequest { TableName = tableName, Key = key, ConsistentRead = true });
        Ensure(
            (ownerResp.Item ?? []).GetValueOrDefault("val")?.S == "secret",
            $"owner credentials (never touched by the resource policy) should still read the unchanged item after the grant/revoke cycle, got {Py.Repr(ownerResp)}");
    }
}
