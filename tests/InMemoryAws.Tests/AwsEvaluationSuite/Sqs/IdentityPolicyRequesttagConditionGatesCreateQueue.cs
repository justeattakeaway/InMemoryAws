// Translated from behavioral/sqs/check_identity_policy_requesttag_condition_gates_create_queue.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SQS.Model;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.identity-policy-requesttag-condition-gates-create-queue</summary>
[Category("AwsEvaluationSuite")]
public sealed class IdentityPolicyRequesttagConditionGatesCreateQueue
{
    private const string Check = "identity-policy-requesttag-condition-gates-create-queue";

    private const string Session = "sim2real-behav-reqtag";
    private const string TagKey = "team";

    /// <summary>
    /// A role whose identity policy allows sqs:CreateQueue only when aws:RequestTag/team equals "a" creates
    /// a queue carrying team=a, then is refused CreateQueue without that tag and again with the tag set to
    /// "b", and neither refused call creates a queue.
    /// </summary>
    [Test]
    [DisplayName("sqs.identity-policy-requesttag-condition-gates-create-queue")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var account = (await ctx.Sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;
        var region = ctx.Region;
        var (roleName, roleArn) = await CreateRole(ctx, account);
        await PutRolePolicy(
            ctx,
            roleName,
            new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(
                    new JsonObject
                    {
                        ["Effect"] = "Allow",
                        ["Action"] = "sqs:CreateQueue",
                        ["Resource"] = "*",
                        ["Condition"] = new JsonObject { ["StringEquals"] = new JsonObject { [$"aws:RequestTag/{TagKey}"] = "a" } },
                    },
                    new JsonObject
                    {
                        ["Effect"] = "Allow",
                        ["Action"] = new JsonArray("sqs:DeleteQueue", "sqs:GetQueueAttributes", "sqs:ListQueueTags", "sqs:TagQueue"),
                        ["Resource"] = "*",
                    }),
            });
        var restrictedSqs = ctx.Client(credentials: await Assume(ctx, roleArn));
        var callerArn = $"arn:aws:sts::{account}:assumed-role/{roleName}/{Session}";

        // Propagation first: the call carrying the tag value the condition requires succeeds, so
        // the denials below come from the condition, not from a policy not yet in effect.
        var nameTagA = FidelityContext.UniqueName("sim2real-behav-reqtag-taga-");
        string urlA = (await UntilAllowed(
            () => restrictedSqs.CreateQueueAsync(new CreateQueueRequest
            {
                QueueName = nameTagA,
                Tags = new Dictionary<string, string> { [TagKey] = "a", ["sim2real"] = Check },
            }),
            BudgetS(ctx, 120.0))).QueueUrl;
        ctx.OnCleanup(Teardown(
            () => restrictedSqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = urlA }),
            "AWS.SimpleQueueService.NonExistentQueue"));

        var liveTags = ((await restrictedSqs.ListQueueTagsAsync(new ListQueueTagsRequest { QueueUrl = urlA })).Tags ?? []);
        Ensure(liveTags.GetValueOrDefault(TagKey) == "a", $"the created queue must carry {TagKey}=a, got {Py.Repr(liveTags)}");

        var nameNoTag = FidelityContext.UniqueName("sim2real-behav-reqtag-notag-");
        ctx.OnCleanup(DeleteIfExists(ctx, nameNoTag));
        var errNoTag = await Error(() => restrictedSqs.CreateQueueAsync(new CreateQueueRequest { QueueName = nameNoTag }));
        Ensure(errNoTag.ErrorCode == "AccessDenied", $"expected AccessDenied with no tag, got {Py.Repr(errNoTag)}");
        Ensure(errNoTag.Message == DeniedMessage(callerArn, region, account, nameNoTag), $"got {Py.Repr(errNoTag)}");

        var nameTagB = FidelityContext.UniqueName("sim2real-behav-reqtag-tagb-");
        ctx.OnCleanup(DeleteIfExists(ctx, nameTagB));
        var errTagB = await Error(() => restrictedSqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = nameTagB,
            Tags = new Dictionary<string, string> { [TagKey] = "b" },
        }));
        Ensure(errTagB.ErrorCode == "AccessDenied", $"expected AccessDenied with team=b, got {Py.Repr(errTagB)}");
        Ensure(errTagB.Message == DeniedMessage(callerArn, region, account, nameTagB), $"got {Py.Repr(errTagB)}");

        // Effect absent: neither refused CreateQueue call created a queue.
        Ensure(!(await QueueExists(ctx, nameNoTag)), $"CreateQueue without the tag must not have created {Py.Repr(nameNoTag)}");
        Ensure(!(await QueueExists(ctx, nameTagB)), $"CreateQueue with team=b must not have created {Py.Repr(nameTagB)}");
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
    /// The exact AccessDenied message real SQS returns when CreateQueue's own request tags do not satisfy
    /// the identity policy's aws:RequestTag condition.
    /// </summary>
    private static string DeniedMessage(string callerArn, string region, string account, string queueName)
    {
        var queueArn = $"arn:aws:sqs:{region}:{account}:{queueName}";
        return $"User: {callerArn} is not authorized to perform: sqs:createqueue on resource: {queueArn} because no identity-based policy allows the sqs:createqueue action";
    }

    private static async Task<AmazonServiceException> Error(Func<Task<CreateQueueResponse>> fn)
    {
        CreateQueueResponse result = default!;
        try
        {
            result = await fn();
        }
        catch (AmazonServiceException exc)
        {
            return exc;
        }

        throw Fail($"expected the call to be refused, but it succeeded: {Py.Repr(result)}");
    }

    private static async Task<CreateQueueResponse> UntilAllowed(Func<Task<CreateQueueResponse>> fn, double timeoutS, double intervalS = 3.0)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;
        string? last = null;

        while (true)
        {
            try
            {
                return await fn();
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "AccessDenied")
                {
                    throw;
                }

                last = exc.ErrorCode;
            }

            if (FidelityTime.Monotonic() > deadline)
            {
                throw Fail($"call never became allowed within {timeoutS}s (last={Py.Repr(last)})");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
        }
    }

    /// <summary>
    /// A teardown deleting the named queue if a refused CreateQueue created it anyway.
    /// </summary>
    private static Func<Task> DeleteIfExists(FidelityContext ctx, string name)
    {
        var sqs = ctx.Sqs;

        async Task RunUndo()
        {
            try
            {
                var url = (await sqs.GetQueueUrlAsync(new GetQueueUrlRequest { QueueName = name })).QueueUrl;
                await sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url });
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode is "AWS.SimpleQueueService.NonExistentQueue" or "QueueDoesNotExist")
                {
                    return;
                }

                throw;
            }
        }

        return RunUndo;
    }

    private static async Task<bool> QueueExists(FidelityContext ctx, string name)
    {
        var sqs = ctx.Sqs;

        try
        {
            await sqs.GetQueueUrlAsync(new GetQueueUrlRequest { QueueName = name });
            return true;
        }
        catch (AmazonServiceException exc)
        {
            if (exc.ErrorCode is "AWS.SimpleQueueService.NonExistentQueue" or "QueueDoesNotExist")
            {
                return false;
            }

            throw;
        }
    }

    private static async Task<(string, string)> CreateRole(FidelityContext ctx, string account)
    {
        var iam = ctx.Iam;
        var name = FidelityContext.UniqueName("sim2real-behav-reqtag-role-");
        JsonNode? trust = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{account}:root" },
                ["Action"] = "sts:AssumeRole",
            }),
        };
        var role = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = name,
            AssumeRolePolicyDocument = Dumps(trust),
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Role;
        ctx.OnCleanup(Teardown(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = name }), "NoSuchEntity"));
        return (name, role.Arn);
    }

    private static async Task<string> PutRolePolicy(FidelityContext ctx, string roleName, JsonNode? doc)
    {
        var iam = ctx.Iam;
        var policyName = FidelityContext.UniqueName("sim2real-behav-reqtag-policy-");
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest { RoleName = roleName, PolicyName = policyName, PolicyDocument = Dumps(doc) });
        ctx.OnCleanup(Teardown(
            () => iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = roleName, PolicyName = policyName }),
            "NoSuchEntity"));
        return policyName;
    }

    private static async Task<AWSCredentials> Assume(FidelityContext ctx, string roleArn, double intervalS = 3.0)
    {
        var sts = ctx.Sts;
        var deadline = FidelityTime.Monotonic() + BudgetS(ctx, 90.0);

        Credentials c = default!;
        while (true)
        {
            try
            {
                c = (await sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = Session })).Credentials;
                break;
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "AccessDenied")
                {
                    throw;
                }

                if (FidelityTime.Monotonic() > deadline)
                {
                    throw new FidelityAssertionException($"role {roleArn} was never assumable", exc);
                }

                await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
            }
        }

        return c;
    }
}
