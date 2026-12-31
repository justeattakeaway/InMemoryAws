// Translated from behavioral/dynamodb/check_resource_policy_explicit_deny_blocks_access_rejected.py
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
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.resource-policy-explicit-deny-blocks-access-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ResourcePolicyExplicitDenyBlocksAccessRejected
{
    /// <summary>
    /// An explicit table resource-policy Deny blocks a role's GetItem with AccessDeniedException, although
    /// the same policy also Allows GetItem and the role has no identity policy of its own.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.resource-policy-explicit-deny-blocks-access-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);

        var ddb = ctx.Dynamo;
        var iam = ctx.Iam;
        var sts = ctx.Sts;
        var accountId = (await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;

        List<IamTag> resourceTags = 
        [
            new IamTag { Key = "sim2real:managed", Value = "true" },
            new IamTag { Key = "sim2real:prefix", Value = "sim2real-behav" },
        ];

        string tableName = "";
        async Task DropTable()
        {
            // Right after DeleteResourcePolicy, DeleteTable briefly raises ResourceInUseException.
            var deadline = FidelityTime.Monotonic() + 45.0;

            while (FidelityTime.Monotonic() < deadline)
            {
                try
                {
                    await ddb.DeleteTableAsync(new DeleteTableRequest { TableName = tableName });
                    return;
                }
                catch (AmazonServiceException err)
                {
                    if (err.ErrorCode != "ResourceInUseException")
                    {
                        throw;
                    }

                    await FidelityTime.Delay(TimeSpan.FromSeconds(5.0));
                }
            }

            await ddb.DeleteTableAsync(new DeleteTableRequest { TableName = tableName });
        }

        tableName = FidelityContext.UniqueName("sim2real-behav-rbp-");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = tableName,
            KeySchema = [new KeySchemaElement { AttributeName = "pk", KeyType = "HASH" }],
            AttributeDefinitions = [new AttributeDefinition { AttributeName = "pk", AttributeType = "S" }],
            BillingMode = "PAY_PER_REQUEST",
            Tags = DynamoTags(resourceTags),
        });
        ctx.OnCleanup(DropTable);
        await ddb.WaitForTableExists(tableName, delaySeconds: 2, maxAttempts: 250);
        var tableArn = (await ddb.DescribeTableAsync(new DescribeTableRequest { TableName = tableName })).Table.TableArn;

        var key = new Dictionary<string, AttributeValue> { ["pk"] = S("item-1") };
        await ddb.PutItemAsync(new PutItemRequest
        {
            TableName = tableName,
            Item = new Dictionary<string, AttributeValue> { ["pk"] = S("item-1"), ["val"] = S("before") },
        });

        // A bare IAM role with NO identity-based policies attached: any DynamoDB
        // access it gets can only come from the table's resource-based policy.
        var roleName = FidelityContext.UniqueName("sim2real-behav-rbp-role-");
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
            Tags = resourceTags,
        })).Role.Arn;
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName }));

        // A brand-new IAM role is not immediately resolvable as a resource-policy Principal (IAM's own eventual
        // consistency) -- retry past the transient 'Invalid principal in policy' ValidationException.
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

        async Task<AmazonDynamoDBClient> AssumeRoleClient()
        {
            var deadline = FidelityTime.Monotonic() + 60.0;
            Exception? lastErr = null;

            while (FidelityTime.Monotonic() < deadline)
            {
                try
                {
                    var creds = (await sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = "sim2real-behav-rbp" })).Credentials;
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

        JsonNode? allowPolicy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(
                new JsonObject
                {
                    ["Sid"] = "AllowRolePutItem",
                    ["Effect"] = "Allow",
                    ["Principal"] = new JsonObject { ["AWS"] = roleArn },
                    ["Action"] = "dynamodb:PutItem",
                    ["Resource"] = tableArn,
                },
                new JsonObject
                {
                    ["Sid"] = "AllowRoleGetItem",
                    ["Effect"] = "Allow",
                    ["Principal"] = new JsonObject { ["AWS"] = roleArn },
                    ["Action"] = "dynamodb:GetItem",
                    ["Resource"] = tableArn,
                },
                new JsonObject
                {
                    ["Sid"] = "DenyRoleGetItem",
                    ["Effect"] = "Deny",
                    ["Principal"] = new JsonObject { ["AWS"] = roleArn },
                    ["Action"] = "dynamodb:GetItem",
                    ["Resource"] = tableArn,
                }),
        };
        await PutResourcePolicyWithRetry(allowPolicy?.DeepClone());
        ctx.OnCleanup(() => ddb.DeleteResourcePolicyAsync(new DeleteResourcePolicyRequest { ResourceArn = tableArn }));

        // One policy version holds Allow(PutItem), Allow(GetItem) and Deny(GetItem): only
        // explicit-Deny-overrides-Allow rejects GetItem, and one propagation wait covers all three.
        // 'succeeded' once the role's PutItem is accepted, otherwise the refusal's error code.
        async Task<string> PutViaRole(AmazonDynamoDBClient roleDdb)
        {
            try
            {
                await roleDdb.PutItemAsync(new PutItemRequest
                {
                    TableName = tableName,
                    Item = new Dictionary<string, AttributeValue> { ["pk"] = S("item-1"), ["val"] = S("written-by-role") },
                });
                return "succeeded";
            }
            catch (AmazonServiceException err)
            {
                return err.ErrorCode;
            }
        }

        // (code, message) of the role's refused GetItem; an accepted read fails the check.
        async Task<(string, string)> GetViaRole(AmazonDynamoDBClient roleDdb)
        {
            try
            {
                await roleDdb.GetItemAsync(new GetItemRequest { TableName = tableName, Key = key, ConsistentRead = true });
            }
            catch (AmazonServiceException err)
            {
                return (err.ErrorCode, err.Message);
            }

            throw Fail("expected the role's GetItem to be denied, but it succeeded");
        }

        var roleDdb = await AssumeRoleClient();

        // Positive control: PutItem is granted only by this policy, so success proves it is live.
        var putCode = "not-yet-tried";
        var deadline = FidelityTime.Monotonic() + 240.0;

        while (FidelityTime.Monotonic() < deadline)
        {
            putCode = await PutViaRole(roleDdb);

            if (putCode == "succeeded")
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(5.0));
        }

        Ensure(putCode == "succeeded", $"expected the resource-policy Allow(PutItem) to take effect, saw {Py.Repr(putCode)}");

        // Same policy version, so the Deny must already be enforced despite the live Allow(GetItem).
        var (getCode, getMessage) = await GetViaRole(roleDdb);
        Ensure(getCode == "AccessDeniedException", $"expected AccessDeniedException, saw {Py.Repr(getCode)}");
        var expected = $"User: arn:aws:sts::{accountId}:assumed-role/{roleName}/sim2real-behav-rbp is not authorized to perform: dynamodb:GetItem on resource: {tableArn} with an explicit deny in a resource-based policy";
        Ensure(getMessage == expected, $"unexpected message {Py.Repr(getMessage)}");

        // The owner's own credentials are unaffected; the role's PutItem overwrote the value.
        var resp2 = await ddb.GetItemAsync(new GetItemRequest { TableName = tableName, Key = key, ConsistentRead = true });
        var actualVal = (resp2.Item ?? []).GetValueOrDefault("val")?.S;
        Ensure(
            actualVal == "written-by-role",
            $"expected the owner's own read to see the role's PutItem-written value 'written-by-role' (unaffected by the resource policy), saw {Py.Repr(actualVal)}");
    }
}
