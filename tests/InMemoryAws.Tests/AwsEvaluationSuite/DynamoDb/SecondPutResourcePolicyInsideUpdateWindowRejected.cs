// Translated from behavioral/dynamodb/check_second_put_resource_policy_inside_update_window_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.ResourcePolicyChecks;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.second-put-resource-policy-inside-update-window-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed partial class SecondPutResourcePolicyInsideUpdateWindowRejected
{
    private const string Check = "second-put-resource-policy-inside-update-window-rejected";
    private const string PendingHead =
        "Attempt to change a resource which is still in use: " +
        "Table is pending previous resource-based policy update: ";

    [GeneratedRegex("^[0-9]{1,255}$")]
    private static partial Regex RevisionShape();

    /// <summary>
    /// A second PutResourcePolicy right after a successful one is refused as in use and leaves the
    /// first policy in force; once the update window passes the same second put is accepted.
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/rbac-considerations.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.second-put-resource-policy-inside-update-window-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = FidelityContext.UniqueName("sim2real-rbp2put-");

        var arn = (await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = name,
            AttributeDefinitions = [new AttributeDefinition("k", ScalarAttributeType.S)],
            KeySchema = [new KeySchemaElement("k", KeyType.HASH)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        })).TableDescription.TableArn;
        ctx.OnCleanup(async () =>
        {
            try
            {
                await Drop(ddb, name);
            }
            catch (ResourceNotFoundException)
            {
            }
        });
        var arnShape = new Regex($"^arn:aws[a-z-]*:dynamodb:{Regex.Escape(ctx.Region)}:{ctx.Account}:table/{Regex.Escape(name)}$");
        Ensure(arnShape.IsMatch(arn), $"CreateTable returned TableArn {Py.Repr(arn)}");
        await ddb.WaitForTableExists(name, delaySeconds: 2, maxAttempts: 150);

        var first = Document(ctx.Account, arn, "FirstReads", "dynamodb:GetItem");
        var second = Document(ctx.Account, arn, "SecondScans", "dynamodb:Scan");
        var revOne = (await ddb.PutResourcePolicyAsync(new PutResourcePolicyRequest { ResourceArn = arn, Policy = first })).RevisionId;
        Ensure(RevisionShape().IsMatch(revOne), $"the first put returned RevisionId {Py.Repr(revOne)}");

        var error = await FidelityContext.CaptureError(() => ddb.PutResourcePolicyAsync(new PutResourcePolicyRequest { ResourceArn = arn, Policy = second }))
            ?? throw Fail("the request should have been refused; it returned a response");
        var (code, message) = (error.Code, error.Message ?? string.Empty);
        Ensure(
            code == "ResourceInUseException"
            && message.StartsWith(PendingHead, StringComparison.Ordinal)
            && message.EndsWith($"update: {name}", StringComparison.Ordinal),
            $"a second put right after the first answered {Py.Repr((code, message))}");

        var held = await PolicyAt(ddb, arn, revOne);
        var sids = Sids(held.Policy);
        Ensure(sids.SequenceEqual(["FirstReads"]), $"after the refused put the policy carries statements {Py.Repr(sids)}");

        var revTwo = (await WhileInUse(() => ddb.PutResourcePolicyAsync(new PutResourcePolicyRequest { ResourceArn = arn, Policy = second }))).RevisionId;
        Ensure(RevisionShape().IsMatch(revTwo), $"the second put returned RevisionId {Py.Repr(revTwo)}");
        Ensure(revTwo != revOne, $"the accepted second put reused revision {Py.Repr(revOne)}");
        var now = await PolicyAt(ddb, arn, revTwo);
        sids = Sids(now.Policy);
        Ensure(sids.SequenceEqual(["SecondScans"]), $"after the accepted put the policy carries statements {Py.Repr(sids)}");
    }

    private static List<string> Sids(string policy) =>
        [.. Loads(policy)["Statement"]!.AsArray().Select(s => s!["Sid"]!.GetValue<string>())];

    /// <summary><paramref name="fn"/>(), re-sent with growing pauses while DynamoDB answers ResourceInUseException.</summary>
    private static async Task<T> WhileInUse<T>(Func<Task<T>> fn)
    {
        var pause = 2.0;
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return await fn();
            }
            catch (ResourceInUseException) when (attempt != 9)
            {
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(pause));
            pause = Math.Min(pause * 1.5, 8.0);
        }
    }

    private static async Task Drop(IAmazonDynamoDB ddb, string name)
    {
        await WhileInUse(() => ddb.DeleteTableAsync(name));
        await ddb.WaitForTableNotExists(name, delaySeconds: 2, maxAttempts: 150);
    }

    /// <summary>GetResourcePolicy once it reports <paramref name="revision"/>; a put becomes readable after a short lag.</summary>
    private static async Task<GetResourcePolicyResponse> PolicyAt(IAmazonDynamoDB ddb, string arn, string revision, double budgetSeconds = 60.0)
    {
        var clock = FidelityTime.StartNew();
        GetResourcePolicyResponse? seen = null;
        while (clock.Elapsed.TotalSeconds < budgetSeconds)
        {
            try
            {
                seen = await ddb.GetResourcePolicyAsync(new GetResourcePolicyRequest { ResourceArn = arn });
                if (seen.RevisionId == revision)
                {
                    return seen;
                }
            }
            catch (PolicyNotFoundException)
            {
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }

        throw Fail($"revision {Py.Repr(revision)} never became readable; last read {Py.Repr(seen?.RevisionId)}");
    }

    private static string Document(string account, string arn, string sid, string action) => Dumps(new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject
        {
            ["Sid"] = sid,
            ["Effect"] = "Allow",
            ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{account}:root" },
            ["Action"] = action,
            ["Resource"] = arn,
        }),
    });
}
