// Translated from behavioral/dynamodb__iam__sts/check_create_table_request_tag_condition_untagged_create_denied.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using DynamoTag = Amazon.DynamoDBv2.Model.Tag;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbIamSts;

/// <summary>dynamodb__iam__sts.create-table-request-tag-condition-untagged-create-denied</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateTableRequestTagConditionUntaggedCreateDenied
{
    private const string PolicyName = "tagged-create-only";
    private static readonly CreateTableRequest Key = new CreateTableRequest
    {
        AttributeDefinitions = [new AttributeDefinition { AttributeName = "pk", AttributeType = "S" }],
        KeySchema = [new KeySchemaElement { AttributeName = "pk", KeyType = "HASH" }],
        BillingMode = "PAY_PER_REQUEST",
    };

    // Refusals a new role or its fresh session credentials give until they propagate.
    private static readonly (string, string, string) Propagating = ("AccessDenied", "AccessDeniedException", "UnrecognizedClientException");

    /// <summary>
    /// A CreateTable grant conditioned on aws:RequestTag refuses a create that carries no tags or another
    /// tag value, and creates no table; the same create carrying the required tag succeeds and the new
    /// table lists that tag. Reference:
    /// https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/attribute-based-access-control.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb__iam__sts.create-table-request-tag-condition-untagged-create-denied")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var iam = ctx.Iam;
        var sts = ctx.Sts;
        var prefix = FidelityContext.UniqueName("sim2real-xsvc-rqt-");
        var role = FidelityContext.UniqueName("sim2real-xsvc-rqt-role-");
        var untagged = $"{prefix}-bare";
        var mistagged = $"{prefix}-other";
        var tagged = $"{prefix}-ok";

        foreach (var name in new[] { untagged, mistagged, tagged })
        {
            ctx.OnCleanup(() => DeleteTable(ddb, name));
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
        await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = role,
            AssumeRolePolicyDocument = Dumps(trust),
            Tags = [new IamTag { Key = "sim2real", Value = "request-tag-condition" }],
        });
        ctx.OnCleanup(() => DeleteRole(iam, role));
        var scope = $"arn:aws:dynamodb:{ctx.Region}:{ctx.Account}:table/{prefix}-*";
        JsonNode? policy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Action"] = new JsonArray("dynamodb:CreateTable", "dynamodb:TagResource"),
                ["Resource"] = scope,
                ["Condition"] = new JsonObject { ["StringEquals"] = new JsonObject { ["aws:RequestTag/sim2real"] = "request-tag-condition" } },
            }),
        };
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest { RoleName = role, PolicyName = PolicyName, PolicyDocument = Dumps(policy) });
        var roleArn = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = role })).Role.Arn;

        var assumed = await UntilAllowed(
            () => sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = "tagged-creator" }),
            Remaining(ctx, 120.0),
            "AssumeRole on the new role");
        var creds = assumed.Credentials;
        var sessionArn = assumed.AssumedRoleUser.Arn;
        var creator = ctx.DynamoClient(credentials: creds);

        var made = await UntilAllowed(
            () => creator.CreateTableAsync(
                With(Key, r =>
                {
                    r.TableName = tagged;
                    r.Tags = [new DynamoTag { Key = "sim2real", Value = "request-tag-condition" }];
                })),
            Remaining(ctx, 150.0),
            "CreateTable carrying the required tag");
        Ensure(made.TableDescription.TableName == tagged, $"the tagged create described {Py.Repr(made.TableDescription.TableName)}");
        await ddb.WaitForTableExists(tagged, delaySeconds: 2, maxAttempts: 90);
        var arn = (await ddb.DescribeTableAsync(new DescribeTableRequest { TableName = tagged })).Table.TableArn;
        var listed = ((await ddb.ListTagsOfResourceAsync(new ListTagsOfResourceRequest { ResourceArn = arn })).Tags ?? []);
        Ensure(
            Py.Equal(listed, new List<DynamoTag> { new DynamoTag { Key = "sim2real", Value = "request-tag-condition" } }),
            $"the table created with the required tag lists {Py.Repr(listed)}");

        foreach (var (name, extra, what) in new[]
        {
            (untagged, (List<DynamoTag>?)null, "a create with no tags"),
            (mistagged, [new DynamoTag { Key = "sim2real", Value = "elsewhere" }], "a create with another tag value"),
        })
        {
            var (code, message) = await Refused(() => creator.CreateTableAsync(
                With(Key, r =>
                {
                    r.TableName = name;
                    r.Tags = extra;
                })));
            Ensure(
                code == "AccessDeniedException" && message.StartsWith("User: ", StringComparison.Ordinal) && message.Contains(" is not authorized to perform: dynamodb:CreateTable on resource: ", StringComparison.Ordinal) && message.EndsWith(" because no identity-based policy allows the dynamodb:CreateTable action", StringComparison.Ordinal),
                $"{what} gave {code} {Py.Repr(message.Replace(sessionArn, "<session>", StringComparison.Ordinal))}, expected AccessDeniedException naming no identity-based policy allowing CreateTable");
            Ensure(await Absent(ddb, name), $"{what} was refused, yet DescribeTable finds the table");
        }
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

    private static async Task<bool> Absent(AmazonDynamoDBClient ddb, string name)
    {
        try
        {
            await ddb.DescribeTableAsync(new DescribeTableRequest { TableName = name });
        }
        catch (AmazonServiceException exc)
        {
            if (exc.ErrorCode == "ResourceNotFoundException")
            {
                return true;
            }

            throw;
        }

        return false;
    }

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

        await ddb.WaitForTableNotExists(name, delaySeconds: 2, maxAttempts: 120);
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
