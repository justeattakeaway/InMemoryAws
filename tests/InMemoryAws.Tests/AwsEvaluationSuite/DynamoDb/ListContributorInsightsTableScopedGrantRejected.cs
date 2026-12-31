// Translated from behavioral/dynamodb/check_list_contributor_insights_table_scoped_grant_rejected.py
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

/// <summary>dynamodb.list-contributor-insights-table-scoped-grant-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListContributorInsightsTableScopedGrantRejected
{
    private const string Check = "list-contributor-insights-table-scoped-grant-rejected";

    private const string Session = "sim2real-ci-reader";
    private const string Policy = "contributor-insights-read";

    /// <summary>
    /// ListContributorInsights is authorized against every table, not the one it names: a grant on the
    /// table's ARN is denied for it while it allows DescribeContributorInsights, and "*" allows it.
    /// Reference:
    /// https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Contributor_Insights_IAM.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.list-contributor-insights-table-scoped-grant-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var iam = ctx.Iam;
        var sts = ctx.Sts;
        var table = FidelityContext.UniqueName("sim2real-ciauth-");
        var role = FidelityContext.UniqueName("sim2real-ciauth-");

        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            KeySchema = [new KeySchemaElement { AttributeName = "pk", KeyType = "HASH" }],
            AttributeDefinitions = [new AttributeDefinition { AttributeName = "pk", AttributeType = "S" }],
            BillingMode = "PAY_PER_REQUEST",
            Tags = [new DynamoTag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(Teardown(() => DropTable(ddb, table), "ResourceNotFoundException"));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);
        var tableArn = (await ddb.DescribeTableAsync(new DescribeTableRequest { TableName = table })).Table.TableArn;

        var scoped = await Reader(ctx, iam, sts, $"{role}-tbl", Grant(tableArn, tableArn));
        var wildcard = await Reader(ctx, iam, sts, $"{role}-all", Grant(tableArn, "*"));

        foreach (var (who, client) in new[] { ("table-scoped", scoped), ("wildcard", wildcard) })
        {
            var described = await UntilAllowed(
                () => client.DescribeContributorInsightsAsync(new DescribeContributorInsightsRequest { TableName = table }),
                $"DescribeContributorInsights under the {who} grant");
            Ensure(
                (described.TableName, described.ContributorInsightsStatus?.Value) == (table, "DISABLED"),
                $"the {who} grant should describe the table's insights as DISABLED, got {Py.Repr(described)}");
        }

        var action = "dynamodb:ListContributorInsights";
        var onResource = $" is not authorized to perform: {action} on resource: arn:";
        var noAllow = $":table/* because no identity-based policy allows the {action} action";
        var (code, message) = await Refusal(() => scoped.ListContributorInsightsAsync(new ListContributorInsightsRequest { TableName = table }));
        Ensure(
            code == "AccessDeniedException" && message.StartsWith("User: arn:", StringComparison.Ordinal) && message.Contains(onResource, StringComparison.Ordinal) && message.EndsWith(noAllow, StringComparison.Ordinal),
            $"ListContributorInsights under a table-scoped grant answered {Py.Repr(code)}, {Py.Repr(message)}");

        var listed = await UntilAllowed(
            () => wildcard.ListContributorInsightsAsync(new ListContributorInsightsRequest { TableName = table }),
            "ListContributorInsights under a grant on \"*\"");
        var summaries = (listed.ContributorInsightsSummaries ?? []);
        Ensure(
            Py.Equal(summaries, Array.Empty<object>()),
            $"listing filtered to a table whose insights are DISABLED returned {Py.Repr(summaries)}, expected no summaries");
        (code, message) = await Refusal(() => scoped.ListContributorInsightsAsync(new ListContributorInsightsRequest()));
        Ensure(
            code == "AccessDeniedException" && message.StartsWith("User: arn:", StringComparison.Ordinal) && message.Contains(onResource, StringComparison.Ordinal) && message.EndsWith(noAllow, StringComparison.Ordinal),
            $"an unfiltered ListContributorInsights under the table grant answered {Py.Repr(code)}, {Py.Repr(message)}");
    }

    /// <summary>
    /// (code, message) that `fn` raised; a success raises AssertionError naming the result.
    /// </summary>
    private static Task<(string Code, string Message)> Refusal<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected the call to be denied, but it returned {Py.Repr(result)}");

    private static async Task DropTable(AmazonDynamoDBClient ddb, string name)
    {
        await ddb.DeleteTableAsync(new DeleteTableRequest { TableName = name });
        await ddb.WaitForTableNotExists(name, delaySeconds: 2, maxAttempts: 90);
    }

    private static string Grant(string tableArn, string listResource)
    {
        return Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(
                new JsonObject { ["Effect"] = "Allow", ["Action"] = "dynamodb:DescribeContributorInsights", ["Resource"] = tableArn },
                new JsonObject { ["Effect"] = "Allow", ["Action"] = "dynamodb:ListContributorInsights", ["Resource"] = listResource }),
        });
    }

    /// <summary>
    /// `call()` retried with backoff past `denied_code` while a new grant propagates.
    /// </summary>
    private static async Task<T> UntilAllowed<T>(Func<Task<T>> call, string what, string deniedCode = "AccessDeniedException", int attempts = 10)
    {
        var delay = 2.0;

        foreach (var attempt in Enumerable.Range(0, attempts))
        {
            try
            {
                return await call();
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != deniedCode || attempt == attempts - 1)
                {
                    throw;
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(delay));
            delay = Math.Min(delay * 1.6, 10.0);
        }

        throw Fail($"{what} never became allowed");
    }

    /// <summary>
    /// A DynamoDB client signed as a new role, trusted by this account, holding only `grant`.
    /// </summary>
    private static async Task<AmazonDynamoDBClient> Reader(FidelityContext ctx, AmazonIdentityManagementServiceClient iam, AmazonSecurityTokenServiceClient sts, string role, string grant)
    {
        JsonNode? trust = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Action"] = "sts:AssumeRole",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{ctx.Account}:root" },
            }),
        };
        var roleArn = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = role,
            AssumeRolePolicyDocument = Dumps(trust),
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Role.Arn;
        ctx.OnCleanup(Teardown(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = role }), "NoSuchEntity"));
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest { RoleName = role, PolicyName = Policy, PolicyDocument = grant });
        ctx.OnCleanup(Teardown(
            () => iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = role, PolicyName = Policy }),
            "NoSuchEntity"));
        var creds = await UntilAllowed(
            async () => (await sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = Session })).Credentials,
            $"assuming role {role}",
            deniedCode: "AccessDenied");
        return ctx.DynamoClient(credentials: creds);
    }
}
