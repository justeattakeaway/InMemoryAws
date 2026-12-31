// Translated from behavioral/dynamodb__iam__sts/check_create_table_request_tag_explicit_deny_rejected.py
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

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbIamSts;

/// <summary>dynamodb__iam__sts.create-table-request-tag-explicit-deny-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateTableRequestTagExplicitDenyRejected
{
    private static readonly IamTag Mark = new IamTag { Key = "sim2real", Value = "create-table-request-tag-deny" };
    private const string PolicyName = "create-by-stage-tag";

    /// <summary>
    /// A Deny on CreateTable conditioned on aws:RequestTag/stage refuses a create carrying that tag value
    /// and creates nothing; another value passes, as does the same create by a role without the Deny.
    /// Reference:
    /// https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/abac-example-use-cases.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb__iam__sts.create-table-request-tag-explicit-deny-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var iam = ctx.Iam;
        var sts = ctx.Sts;
        var prefix = FidelityContext.UniqueName("sim2real-xsvc-abac-");
        var openName = $"{prefix}-open";
        var frozenName = $"{prefix}-frozen";
        var scope = $"arn:aws:dynamodb:{ctx.Region}:{ctx.Account}:table/{prefix}*";
        var frozenArn = $"arn:aws:dynamodb:{ctx.Region}:{ctx.Account}:table/{frozenName}";

        JsonNode? allow = new JsonObject
        {
            ["Effect"] = "Allow",
            ["Resource"] = scope,
            ["Action"] = new JsonArray("dynamodb:CreateTable", "dynamodb:TagResource", "dynamodb:DescribeTable"),
        };
        JsonNode? deny = new JsonObject
        {
            ["Effect"] = "Deny",
            ["Resource"] = scope,
            ["Action"] = "dynamodb:CreateTable",
            ["Condition"] = new JsonObject { ["StringEquals"] = new JsonObject { ["aws:RequestTag/stage"] = "frozen" } },
        };
        var (guarded, caller) = await RoleClient(
            ctx,
            iam,
            sts,
            FidelityContext.UniqueName("sim2real-xsvc-abac-deny-"),
            new JsonArray(allow?.DeepClone(), deny?.DeepClone()));
        var (plain, _) = await RoleClient(
            ctx,
            iam,
            sts,
            FidelityContext.UniqueName("sim2real-xsvc-abac-plain-"),
            new JsonArray((JsonNode?)allow?.DeepClone()));

        ctx.OnCleanup(() => DropTable(ddb, openName));
        var made = await ThroughDenial(() => Create(guarded, openName, "open"), Remaining(ctx, 150.0), "CreateTable tagged stage=open");
        Ensure(made.TableName == openName, $"CreateTable returned table {Py.Repr(made.TableName)}");
        await ddb.WaitForTableExists(openName, delaySeconds: 2, maxAttempts: 90);
        Ensure(await StageTag(ddb, made.TableArn, Remaining(ctx, 60.0)) == "open", "the table created with stage=open does not carry that tag value");

        ctx.OnCleanup(() => DropTable(ddb, frozenName));
        var (code, msg) = await Refused(() => Create(guarded, frozenName, "frozen"));
        msg = msg.Replace(caller, "<session>", StringComparison.Ordinal).Replace(frozenArn, "<table>", StringComparison.Ordinal);
        var want = "User: <session> is not authorized to perform: dynamodb:CreateTable on resource: <table> with an explicit deny in an identity-based policy";
        Ensure(
            (code, msg) == ("AccessDeniedException", want),
            $"CreateTable tagged stage=frozen gave {code} {Py.Repr(msg)} (session and table masked); expected AccessDeniedException {Py.Repr(want)}");
        (code, msg) = await Refused(() => ddb.DescribeTableAsync(new DescribeTableRequest { TableName = frozenName }));
        msg = msg.Replace(frozenName, "<name>", StringComparison.Ordinal);
        want = "Requested resource not found: Table: <name> not found";
        Ensure(
            (code, msg) == ("ResourceNotFoundException", want),
            $"after the denied create, DescribeTable gave {code} {Py.Repr(msg)} (name masked); expected ResourceNotFoundException for a table that was never created");

        var again = await ThroughDenial(
            () => Create(plain, frozenName, "frozen"),
            Remaining(ctx, 150.0),
            "CreateTable tagged stage=frozen without a Deny");
        Ensure(again.TableName == frozenName, $"CreateTable returned {Py.Repr(again.TableName)}");
        await ddb.WaitForTableExists(frozenName, delaySeconds: 2, maxAttempts: 90);
        Ensure(
            await StageTag(ddb, again.TableArn, Remaining(ctx, 60.0)) == "frozen",
            "the table the role without a Deny created does not carry stage=frozen");
    }

    /// <summary>
    /// cap_s, or what the runner has left less a margin, whichever is smaller.
    /// </summary>
    private static double Remaining(FidelityContext ctx, double capS)
    {
        double? left = ctx.TimeLeftSeconds;
        return left is null ? capS : Math.Max(1.0, Math.Min(capS, left!.Value - 15.0));
    }

    /// <summary>
    /// (code, message) of the ClientError call() raises; a success fails the check.
    /// </summary>
    private static Task<(string Code, string Message)> Refused<T>(Func<Task<T>> call) =>
        IamFidelity.Error(call, outValue => $"the call was expected to be refused but returned {Py.Repr(outValue)}");

    /// <summary>
    /// call() retried through AccessDenied while an IAM change propagates (10 tries at most).
    /// </summary>
    private static async Task<T> ThroughDenial<T>(Func<Task<T>> call, double budgetS, string label)
    {
        var stop = FidelityTime.Monotonic() + budgetS;
        var pause = 1.0;

        foreach (var attempt in Enumerable.Range(0, 10))
        {
            try
            {
                return await call();
            }
            catch (AmazonServiceException exc)
            {
                var code = exc.ErrorCode;

                if (code is not ("AccessDenied" or "AccessDeniedException") || attempt == 9)
                {
                    throw;
                }

                if (FidelityTime.Monotonic() + pause > stop)
                {
                    throw Fail($"{label} still answered {code} after {budgetS:F0}s");
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(pause));
            pause = Math.Min(pause * 2, 30.0);
        }

        throw Fail($"{label} never went through");
    }

    /// <summary>
    /// Delete the table if it exists (once it leaves CREATING) and wait until it is gone.
    /// </summary>
    private static async Task DropTable(AmazonDynamoDBClient ddb, string name)
    {
        try
        {
            await ddb.DeleteTableAsync(new DeleteTableRequest { TableName = name });
        }
        catch (AmazonServiceException exc)
        {
            var code = exc.ErrorCode;

            if (code == "ResourceNotFoundException")
            {
                return;
            }

            if (code != "ResourceInUseException")
            {
                throw;
            }

            await ddb.WaitForTableExists(name, delaySeconds: 2, maxAttempts: 90);
            await ddb.DeleteTableAsync(new DeleteTableRequest { TableName = name });
        }

        await ddb.WaitForTableNotExists(name, delaySeconds: 2, maxAttempts: 120);
    }

    private static async Task DropRole(AmazonIdentityManagementServiceClient iam, string role)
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

    /// <summary>
    /// The table's `stage` tag value once ListTagsOfResource reports one.
    /// </summary>
    private static async Task<string> StageTag(AmazonDynamoDBClient ddb, string arn, double budgetS)
    {
        var stop = FidelityTime.Monotonic() + budgetS;

        while (true)
        {
            var found = ((await ddb.ListTagsOfResourceAsync(new ListTagsOfResourceRequest { ResourceArn = arn })).Tags ?? []).ToDictionary(t => t.Key, t => t.Value);

            if (found.ContainsKey("stage"))
            {
                return found["stage"];
            }

            if (FidelityTime.Monotonic() > stop)
            {
                throw Fail($"the table listed tags {Py.Repr(found.Keys.Order(StringComparer.Ordinal).ToList())} and no stage tag");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2.0));
        }
    }

    private static async Task<TableDescription> Create(AmazonDynamoDBClient ddb, string name, string stage)
    {
        return (await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = name,
            BillingMode = "PAY_PER_REQUEST",
            AttributeDefinitions = [new AttributeDefinition { AttributeName = "sku", AttributeType = "S" }],
            KeySchema = [new KeySchemaElement { AttributeName = "sku", KeyType = "HASH" }],
            Tags = [.. DynamoTags([Mark]), new DynamoTag { Key = "stage", Value = stage }],
        })).TableDescription;
    }

    /// <summary>
    /// A dynamodb client acting as a new role holding the given inline statements.
    /// </summary>
    private static async Task<(AmazonDynamoDBClient, string)> RoleClient(FidelityContext ctx, AmazonIdentityManagementServiceClient iam, AmazonSecurityTokenServiceClient sts, string name, JsonNode? statements)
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
        var arn = (await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = name, AssumeRolePolicyDocument = Dumps(trust), Tags = [Mark] })).Role.Arn;
        ctx.OnCleanup(() => DropRole(iam, name));
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = name,
            PolicyName = PolicyName,
            PolicyDocument = Dumps(new JsonObject { ["Version"] = "2012-10-17", ["Statement"] = statements?.DeepClone() }),
        });
        var session = await ThroughDenial(
            () => sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = arn, RoleSessionName = "tagged-creator" }),
            Remaining(ctx, 120.0),
            "AssumeRole on a new role");
        var keys = session.Credentials;
        var client = ctx.DynamoClient(credentials: keys);
        return (client, session.AssumedRoleUser.Arn);
    }
}
