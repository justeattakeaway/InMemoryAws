// Translated from behavioral/dynamodb/check_describe_contributor_insights_index_under_table_grant_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using DynamoTag = Amazon.DynamoDBv2.Model.Tag;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.describe-contributor-insights-index-under-table-grant-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DescribeContributorInsightsIndexUnderTableGrantRejected
{
    private const string Check = "describe-contributor-insights-index-under-table-grant-rejected";

    private const string Session = "sim2real-ci-index";
    private const string Policy = "insights-describe";
    private const string Index = "by-region";

    /// <summary>
    /// DescribeContributorInsights naming a global secondary index is authorized against the index
    /// resource: a grant on the table alone answers for the table and is denied for its index. Reference:
    /// https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Contributor_Insights_IAM.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.describe-contributor-insights-index-under-table-grant-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var iam = ctx.Iam;
        var sts = ctx.Sts;
        var table = FidelityContext.UniqueName("sim2real-ciidx-");
        var role = FidelityContext.UniqueName("sim2real-ciidx-");

        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            KeySchema = [new KeySchemaElement { AttributeName = "pk", KeyType = "HASH" }],
            AttributeDefinitions = 
            [
                new AttributeDefinition { AttributeName = "pk", AttributeType = "S" },
                new AttributeDefinition { AttributeName = "region", AttributeType = "S" },
            ],
            GlobalSecondaryIndexes = 
            [
                new GlobalSecondaryIndex
                {
                    IndexName = Index,
                    KeySchema = [new KeySchemaElement { AttributeName = "region", KeyType = "HASH" }],
                    Projection = new Projection { ProjectionType = "KEYS_ONLY" },
                },
            ],
            BillingMode = "PAY_PER_REQUEST",
            Tags = [new DynamoTag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(Teardown(() => RemoveTable(ddb, table), "ResourceNotFoundException"));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);
        var tableArn = (await ddb.DescribeTableAsync(new DescribeTableRequest { TableName = table })).Table.TableArn;
        var indexArn = $"{tableArn}/index/{Index}";

        var tableOnly = await SignedAs(ctx, iam, sts, $"{role}-t", new JsonArray((JsonNode?)tableArn));
        var withIndex = await SignedAs(ctx, iam, sts, $"{role}-i", new JsonArray(tableArn, indexArn));

        foreach (var (who, client) in new[] { ("table-only", tableOnly), ("table-and-index", withIndex) })
        {
            var seen = await RetryDenied(
                () => client.DescribeContributorInsightsAsync(new DescribeContributorInsightsRequest { TableName = table }),
                $"table-level describe under the {who} grant",
                "AccessDeniedException");
            Ensure(
                (seen.TableName, seen.ContributorInsightsStatus?.Value) == (table, "DISABLED"),
                $"the {who} grant described the table as {Py.Repr(seen)}");
        }

        var onIndex = await RetryDenied(
            () => withIndex.DescribeContributorInsightsAsync(new DescribeContributorInsightsRequest { TableName = table, IndexName = Index }),
            "index-level describe under the grant naming the index",
            "AccessDeniedException");
        Ensure(
            (onIndex.TableName, onIndex.IndexName, onIndex.ContributorInsightsStatus?.Value) == (table, Index, "DISABLED"),
            $"the grant naming the index described it as {Py.Repr(onIndex)}");

        var (code, message) = await Denial(() => tableOnly.DescribeContributorInsightsAsync(new DescribeContributorInsightsRequest
        {
            TableName = table,
            IndexName = Index,
        }));
        var action = "dynamodb:DescribeContributorInsights";
        Ensure(
            code == "AccessDeniedException" && message.StartsWith("User: arn:", StringComparison.Ordinal) && message.Contains($" is not authorized to perform: {action} on resource: arn:", StringComparison.Ordinal) && message.EndsWith($"/index/{Index} because no identity-based policy allows the {action} action", StringComparison.Ordinal),
            $"describing the index under a table-only grant answered {Py.Repr(code)}, {Py.Repr(message)}");
    }

    /// <summary>
    /// (code, message) `fn` raised; an unexpected success raises AssertionError with the result.
    /// </summary>
    private static Task<(string Code, string Message)> Denial<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected an authorization refusal, the call returned {Py.Repr(result)}");

    private static async Task RemoveTable(AmazonDynamoDBClient ddb, string name)
    {
        await ddb.DeleteTableAsync(new DeleteTableRequest { TableName = name });
        await ddb.WaitForTableNotExists(name, delaySeconds: 2, maxAttempts: 90);
    }

    /// <summary>
    /// `call()` retried with growing pauses while `code` says a fresh grant has not landed.
    /// </summary>
    private static async Task<T> RetryDenied<T>(Func<Task<T>> call, string what, string code, int tries = 10)
    {
        var pause = 2.0;

        foreach (var n in Enumerable.Range(0, tries))
        {
            try
            {
                return await call();
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != code || n == tries - 1)
                {
                    throw;
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(pause));
            pause = Math.Min(pause * 1.6, 10.0);
        }

        throw Fail($"{what} was still refused after {tries} tries");
    }

    /// <summary>
    /// A DynamoDB client for a new role allowed DescribeContributorInsights on `resources` only.
    /// </summary>
    private static async Task<AmazonDynamoDBClient> SignedAs(FidelityContext ctx, AmazonIdentityManagementServiceClient iam, AmazonSecurityTokenServiceClient sts, string role, JsonNode? resources)
    {
        var trust = Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Action"] = "sts:AssumeRole",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{ctx.Account}:root" },
            }),
        });
        var arn = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = role,
            AssumeRolePolicyDocument = trust,
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Role.Arn;
        ctx.OnCleanup(Teardown(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = role }), "NoSuchEntity"));
        var grant = Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Action"] = "dynamodb:DescribeContributorInsights",
                ["Resource"] = resources?.DeepClone(),
            }),
        });
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest { RoleName = role, PolicyName = Policy, PolicyDocument = grant });
        ctx.OnCleanup(Teardown(
            () => iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = role, PolicyName = Policy }),
            "NoSuchEntity"));
        var creds = await RetryDenied(
            async () => (await sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = arn, RoleSessionName = Session })).Credentials,
            $"AssumeRole of {role}",
            "AccessDenied");
        return ctx.DynamoClient(credentials: creds);
    }
}
