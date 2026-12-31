// Translated from behavioral/dynamodb/check_list_contributor_insights_needs_wildcard_resource_table_scoped_policy_rejected.py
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

/// <summary>dynamodb.list-contributor-insights-needs-wildcard-resource-table-scoped-policy-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListContributorInsightsNeedsWildcardResourceTableScopedPolicyRejected
{
    private const string Check = "list-contributor-insights-needs-wildcard-resource-table-scoped-policy-rejected";

    private static readonly List<string> Actions = ["dynamodb:DescribeContributorInsights", "dynamodb:ListContributorInsights"];

    /// <summary>
    /// ListContributorInsights has no resource type, so only a policy on "*" authorizes it; one on the
    /// table ARN authorizes DescribeContributorInsights for that table but not the list, which a "*" policy
    /// reads as the owner does, with the table's insights ENABLED. Reference:
    /// https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Contributor_Insights_IAM.html
    /// Reference:
    /// https://docs.aws.amazon.com/service-authorization/latest/reference/list_amazondynamodb.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.list-contributor-insights-needs-wildcard-resource-table-scoped-policy-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var iam = ctx.Iam;
        var sts = ctx.Sts;
        var table = FidelityContext.UniqueName("sim2real-ciauth-");

        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            AttributeDefinitions = [new AttributeDefinition { AttributeName = "pk", AttributeType = "S" }],
            KeySchema = [new KeySchemaElement { AttributeName = "pk", KeyType = "HASH" }],
            BillingMode = "PAY_PER_REQUEST",
            Tags = [new DynamoTag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(Teardown(() => DropTable(ddb, table), "ResourceNotFoundException"));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);
        var tableArn = $"arn:aws:dynamodb:{ctx.Region}:{ctx.Account}:table/{table}";

        var owner = await ddb.DescribeContributorInsightsAsync(new DescribeContributorInsightsRequest { TableName = table });
        Ensure(
            (owner.TableName, owner.ContributorInsightsStatus.Value) == (table, "DISABLED"),
            $"the owner's DescribeContributorInsights gave {Py.Repr(owner.TableName)}/{Py.Repr(owner.ContributorInsightsStatus.Value)}, expected the new table DISABLED");

        // Only a table with insights on is listed, so turn them on before comparing the lists.
        await ddb.UpdateContributorInsightsAsync(new UpdateContributorInsightsRequest { TableName = table, ContributorInsightsAction = "ENABLE" });
        var deadline = FidelityTime.Monotonic() + Math.Min(180.0, Math.Max(10.0, ctx.TimeLeftSeconds - 120.0));

        while (true)
        {
            var status = (await ddb.DescribeContributorInsightsAsync(new DescribeContributorInsightsRequest { TableName = table })).ContributorInsightsStatus.Value;

            if (status == "ENABLED")
            {
                break;
            }

            Ensure(FidelityTime.Monotonic() < deadline, $"the table's insights stayed {Py.Repr(status)}, not ENABLED");
            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        List<(string, string?, string)> want = [(table, null, "ENABLED")];
        var ownerList = await Summaries(ddb, table);
        Ensure(
            ownerList.SequenceEqual(want),
            $"the owner's ListContributorInsights returned {Py.Repr(ownerList)}, expected only the table itself ENABLED");

        var wideName = FidelityContext.UniqueName("sim2real-ciwide-");
        var wide = await AsRole(ctx, sts, await MakeRole(ctx, iam, wideName, "*"), "wide");
        var got = await DescribeOnceEffective(wide, table);
        Ensure(
            (got.TableName, got.ContributorInsightsStatus.Value) == (table, "ENABLED"),
            $"under a '*' policy DescribeContributorInsights gave {Py.Repr(got.TableName)}/{Py.Repr(got.ContributorInsightsStatus.Value)}");
        var wideList = await Summaries(wide, table);
        Ensure(wideList.SequenceEqual(want), $"under a '*' policy ListContributorInsights returned {Py.Repr(wideList)}, expected {Py.Repr(want)}");

        var narrowName = FidelityContext.UniqueName("sim2real-cinarrow-");
        var narrow = await AsRole(ctx, sts, await MakeRole(ctx, iam, narrowName, tableArn), "narrow");
        got = await DescribeOnceEffective(narrow, table);
        Ensure(
            (got.TableName, got.ContributorInsightsStatus.Value) == (table, "ENABLED"),
            $"under a table-scoped policy DescribeContributorInsights gave {Py.Repr(got.TableName)}/{Py.Repr(got.ContributorInsightsStatus.Value)}");

        var (code, message) = await Refusal(() => narrow.ListContributorInsightsAsync(new ListContributorInsightsRequest { TableName = table }));
        Ensure(code == "AccessDeniedException", $"ListContributorInsights under a table-scoped policy gave {Py.Repr(code)}");
        // The principal and the account vary by run; the action, the wildcard resource and the
        // reason do not, and the refusal never names the table it was asked about.
        Ensure(
            message.StartsWith("User: arn:aws:sts::", StringComparison.Ordinal) && message.EndsWith(" because no identity-based policy allows the dynamodb:ListContributorInsights action", StringComparison.Ordinal),
            $"ListContributorInsights under a table-scoped policy gave the message {Py.Repr(message)}");
        Ensure(
            message.Contains("is not authorized to perform: dynamodb:ListContributorInsights", StringComparison.Ordinal),
            $"the refusal does not name the list action: {Py.Repr(message)}");
        Ensure(
            message.Contains(":table/* ", StringComparison.Ordinal) && !message.Contains(table, StringComparison.Ordinal),
            $"the refusal does not name the table wildcard as its resource: {Py.Repr(message)}");

        // The refused list changed nothing: the table's insights stay ENABLED for its owner.
        var after = await ddb.DescribeContributorInsightsAsync(new DescribeContributorInsightsRequest { TableName = table });
        Ensure(
            after.ContributorInsightsStatus.Value == "ENABLED",
            $"after the refused list the table's insights read {Py.Repr(after.ContributorInsightsStatus.Value)}");
    }

    /// <summary>
    /// (code, message) of the error `fn` raises; an unexpected success raises instead.
    /// </summary>
    private static Task<(string Code, string Message)> Refusal<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"the call was expected to be refused but returned {Py.Repr(result)}");

    private static async Task DropTable(AmazonDynamoDBClient ddb, string name)
    {
        await ddb.DeleteTableAsync(new DeleteTableRequest { TableName = name });
        await ddb.WaitForTableNotExists(name, delaySeconds: 2, maxAttempts: 90);
    }

    /// <summary>
    /// A role this account may assume, allowed the two read actions on `resource` only.
    /// </summary>
    private static async Task<string> MakeRole(FidelityContext ctx, AmazonIdentityManagementServiceClient iam, string name, string resource)
    {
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
        var arn = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = name,
            AssumeRolePolicyDocument = Dumps(trust),
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Role.Arn;
        ctx.OnCleanup(Teardown(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = name }), "NoSuchEntity"));
        JsonNode? policy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = ToJson(Actions), ["Resource"] = resource }),
        };
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest { RoleName = name, PolicyName = "insights-read", PolicyDocument = Dumps(policy) });
        ctx.OnCleanup(Teardown(
            () => iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = name, PolicyName = "insights-read" }),
            "NoSuchEntity"));
        return arn;
    }

    /// <summary>
    /// A DynamoDB client signed as `arn`; a fresh role's trust propagates, so retry a refusal.
    /// </summary>
    private static async Task<AmazonDynamoDBClient> AsRole(FidelityContext ctx, AmazonSecurityTokenServiceClient sts, string arn, string session)
    {
        AssumeRoleResponse creds = default!;
        foreach (var attempt in Enumerable.Range(0, 10))
        {
            try
            {
                creds = await sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = arn, RoleSessionName = session, DurationSeconds = 900 });
                break;
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "AccessDenied" || attempt == 9)
                {
                    throw;
                }

                await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(Math.Pow(2, attempt), 10)));
            }
        }

        var c = creds.Credentials;
        return ctx.DynamoClient(credentials: c);
    }

    /// <summary>
    /// DescribeContributorInsights as a fresh role, retrying only while its policy propagates.
    /// </summary>
    private static async Task<DescribeContributorInsightsResponse> DescribeOnceEffective(AmazonDynamoDBClient client, string table)
    {
        foreach (var attempt in Enumerable.Range(0, 10))
        {
            try
            {
                return await client.DescribeContributorInsightsAsync(new DescribeContributorInsightsRequest { TableName = table });
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "AccessDeniedException" || attempt == 9)
                {
                    throw;
                }

                await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(Math.Pow(2, attempt), 10)));
            }
        }

        throw Fail("unreachable");
    }

    /// <summary>
    /// (table, index, status) of each summary ListContributorInsights returns for `table`.
    /// </summary>
    private static async Task<List<(string, string?, string)>> Summaries(AmazonDynamoDBClient client, string table)
    {
        var listed = ((await client.ListContributorInsightsAsync(new ListContributorInsightsRequest { TableName = table })).ContributorInsightsSummaries ?? []);
        return listed.Select(s => (s.TableName, (string?)s.IndexName, s.ContributorInsightsStatus.Value)).ToList();
    }
}
