// Translated from behavioral/iam__sqs__sts/check_overly_permissive_get_queue_attributes_without_permission_denied.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SQS;
using Amazon.SQS.Model;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.IamSqsSts;

/// <summary>iam__sqs__sts.overly-permissive-get-queue-attributes-without-permission-denied</summary>
[Category("AwsEvaluationSuite")]
public sealed class OverlyPermissiveGetQueueAttributesWithoutPermissionDenied
{
    private const string Check = "overly-permissive-get-queue-attributes-without-permission-denied";

    private const string Session = "sim2real-behav-gqa";
    private static readonly (string, string) TokenNotYet = ("InvalidClientTokenId", "The security token included in the request is invalid.");

    /// <summary>
    /// GetQueueAttributes by a role with no identity-based permissions is denied with the exact
    /// AccessDenied message naming sqs:GetQueueAttributes; granting that exact action on the queue's ARN
    /// then lets the identical call return the queue's own attributes.
    /// </summary>
    [Test]
    [DisplayName("iam__sqs__sts.overly-permissive-get-queue-attributes-without-permission-denied")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var account = (await ctx.Sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;

        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-behav-ovp-gqa-"),
            Attributes = new Dictionary<string, string> { ["VisibilityTimeout"] = "45" },
            Tags = new Dictionary<string, string> { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url }));
        var queueArn = ((await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes ?? [])["QueueArn"];

        var (roleName, roleArn) = await CreateRole(ctx, account);
        var caller = $"arn:aws:sts::{account}:assumed-role/{roleName}/{Session}";
        var roleCreds = await Assume(ctx, roleArn);
        await WaitForCredentialsActive(ctx, roleCreds);
        var roleSqs = ctx.Client(credentials: roleCreds);

        var gqaDenied = Denied(caller, "sqs:getqueueattributes", queueArn);

        // baseline: a role with no identity-based policy at all is denied
        await ExpectError(
            () => roleSqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["All"] }),
            gqaDenied.Item1, gqaDenied.Item2);

        // restore: granting that exact principal sqs:GetQueueAttributes on this queue's ARN --
        // the one thing that changes -- is what flips the identical call
        await GrantIdentityPolicy(ctx, roleName, "sqs:GetQueueAttributes", queueArn);
        var attrs = await PollGetUntilAllowed(roleSqs, url, gqaDenied, timeoutS: 120, intervalS: 3);

        // effect proven: the now-allowed call returns the queue's own attributes
        Ensure(
            attrs.GetValueOrDefault("VisibilityTimeout") == "45",
            $"expected the allowed GetQueueAttributes to return VisibilityTimeout '45', got {Py.Repr(attrs)}");
        Ensure(
            attrs.GetValueOrDefault("QueueArn") == queueArn,
            $"expected the allowed GetQueueAttributes to return QueueArn {Py.Repr(queueArn)}, got {Py.Repr(attrs)}");
    }

    /// <summary>
    /// The exact (code, message) real SQS returns for a principal with no identity grant.
    /// </summary>
    private static (string, string) Denied(string callerArn, string action, string queueArn)
    {
        return ("AccessDenied", $"User: {callerArn} is not authorized to perform: {action} on resource: {queueArn} because no identity-based policy allows the {action} action");
    }

    private static (string, string) Pair(AmazonServiceException exc) => (exc.ErrorCode, exc.Message);

    /// <summary>
    /// Assert `fn()` raises exactly `(code, message)`.
    /// </summary>
    private static async Task ExpectError<T, T2>(Func<Task<GetQueueAttributesResponse>> fn, T code, T2 message)
    {
        GetQueueAttributesResponse result = default!;
        try
        {
            result = await fn();
        }
        catch (AmazonServiceException exc)
        {
            var got = Pair(exc);
            Ensure(Py.Equal(got, (code, message)), $"expected {Py.Repr((code, message))}, got {Py.Repr(got)}");
            return;
        }

        throw Fail($"expected {Py.Str(code)} but the call succeeded: {Py.Repr(result)}");
    }

    private static async Task<(string, string)> CreateRole(FidelityContext ctx, string account)
    {
        var iam = ctx.Iam;
        var name = FidelityContext.UniqueName("sim2real-behav-gqarole-");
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
        await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = name,
            AssumeRolePolicyDocument = Dumps(trust),
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(() => DeleteRole(iam, name));
        return (name, $"arn:aws:iam::{account}:role/{name}");
    }

    private static async Task DeleteRole(AmazonIdentityManagementServiceClient iam, string name)
    {
        foreach (var policyName in ((await iam.ListRolePoliciesAsync(new ListRolePoliciesRequest { RoleName = name })).PolicyNames ?? []))
        {
            await iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = name, PolicyName = policyName });
        }

        await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = name });
    }

    private static async Task GrantIdentityPolicy(FidelityContext ctx, string roleName, string action, string resourceArn)
    {
        var iam = ctx.Iam;
        var policyName = "sim2real-allow";
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = roleName,
            PolicyName = policyName,
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = action, ["Resource"] = resourceArn }),
            }),
        });
    }

    /// <summary>
    /// Session credentials for `role_arn`; AssumeRole retries only the exact denial a new role's trust
    /// answers while it propagates.
    /// </summary>
    private static async Task<AWSCredentials> Assume(FidelityContext ctx, string roleArn)
    {
        var sts = ctx.Sts;
        var me = (await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Arn;
        var notYet = ("AccessDenied", $"User: {me} is not authorized to perform: sts:AssumeRole on resource: {roleArn}");
        var deadline = FidelityTime.Monotonic() + 90.0;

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
                if (Pair(exc) != notYet || FidelityTime.Monotonic() > deadline)
                {
                    throw;
                }

                await FidelityTime.Delay(TimeSpan.FromSeconds(3));
            }
        }

        return c;
    }

    /// <summary>
    /// Block until the assumed session itself authenticates (distinct from its authorization), retrying
    /// only the exact refusal of a token STS has not yet propagated.
    /// </summary>
    private static async Task WaitForCredentialsActive(FidelityContext ctx, AWSCredentials creds, double timeoutS = 60.0, double intervalS = 3.0)
    {
        var sts = ctx.StsClient(credentials: creds);
        var deadline = FidelityTime.Monotonic() + timeoutS;

        while (true)
        {
            try
            {
                await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest());
                return;
            }
            catch (AmazonServiceException exc)
            {
                if (Pair(exc) != TokenNotYet || FidelityTime.Monotonic() >= deadline)
                {
                    throw;
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
        }
    }

    /// <summary>
    /// GetQueueAttributes, retrying only the exact `not_yet` denial while the grant propagates.
    /// </summary>
    private static async Task<Dictionary<string, string>> PollGetUntilAllowed(AmazonSQSClient roleSqs, string url, (string, string) notYet, double timeoutS = 120.0, double intervalS = 3.0)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;

        while (true)
        {
            try
            {
                return ((await roleSqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["All"] })).Attributes ?? []);
            }
            catch (AmazonServiceException exc)
            {
                if (Pair(exc) != notYet || FidelityTime.Monotonic() >= deadline)
                {
                    throw;
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
        }
    }
}
