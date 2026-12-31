// Translated from behavioral/sqs/check_overly_permissive_send_without_permission_denied.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SQS;
using Amazon.SQS.Model;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.overly-permissive-send-without-permission-denied</summary>
[Category("AwsEvaluationSuite")]
public sealed class OverlyPermissiveSendWithoutPermissionDenied
{
    private const string Check = "overly-permissive-send-without-permission-denied";

    /// <summary>
    /// SendMessage by a same-account principal is allowed by an identity policy alone, while an
    /// account-wide AddPermission grant alone leaves it AccessDenied; adding the identity policy restores
    /// access, since for same-account principals AddPermission needs a paired identity allow.
    /// </summary>
    [Test]
    [DisplayName("sqs.overly-permissive-send-without-permission-denied")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var sts = ctx.Sts;
        var ownAccountId = (await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;

        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-behav-ovp-send-"),
            Tags = new Dictionary<string, string> { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url }));
        var queueArn = ((await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes ?? [])["QueueArn"];

        var (userA, keyAId, keyASecret) = await CreateRestrictedIamUser(ctx);
        var (userB, keyBId, keyBSecret) = await CreateRestrictedIamUser(ctx);
        var sqsA = ctx.Client(credentials: new BasicAWSCredentials(keyAId, keyASecret));
        var sqsB = ctx.Client(credentials: new BasicAWSCredentials(keyBId, keyBSecret));
        await WaitForCredentialsActive(ctx, keyAId, keyASecret);
        await WaitForCredentialsActive(ctx, keyBId, keyBSecret);

        // baseline: neither principal has any grant, and the queue has no resource policy
        // at all, so both are denied.
        var arnA = $"arn:aws:iam::{ownAccountId}:user/{userA}";
        var arnB = $"arn:aws:iam::{ownAccountId}:user/{userB}";
        var errA = await ClientError(() => sqsA.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = "a-should-be-denied" }));
        Ensure(errA.ErrorCode == "AccessDenied", $"expected AccessDenied for principal A with no grant, got {Py.Repr(errA)}");
        Ensure(errA.Message == DeniedMessage(arnA, queueArn), $"got {Py.Repr(errA)}");
        var errB = await ClientError(() => sqsB.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = "b-should-be-denied" }));
        Ensure(errB.ErrorCode == "AccessDenied", $"expected AccessDenied for principal B with no grant, got {Py.Repr(errB)}");
        Ensure(errB.Message == DeniedMessage(arnB, queueArn), $"got {Py.Repr(errB)}");

        // effect absent: neither denied attempt enqueued anything
        var attrs = ((await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest
        {
            QueueUrl = url,
            AttributeNames = ["ApproximateNumberOfMessages"],
        })).Attributes ?? []);
        Ensure(
            attrs["ApproximateNumberOfMessages"] == "0",
            $"a denied send must not have enqueued anything; got ApproximateNumberOfMessages={Py.Repr(attrs["ApproximateNumberOfMessages"])}");

        // leg A: an identity-based allow ALONE for principal A -- the queue still has no
        // resource policy of any kind. Timed, so the negative leg below can calibrate its
        // window to this run's OWN measured latency rather than a borrowed guess.
        var legAStart = FidelityTime.Monotonic();
        await GrantIdentityPolicy(ctx, userA, "sqs:SendMessage", queueArn);
        var msgIdA = await PollSendUntilAllowed(sqsA, url, "identity-only-body", timeoutS: 120, intervalS: 3);
        var legALatencyS = FidelityTime.Monotonic() - legAStart;
        Ensure(!string.IsNullOrEmpty(msgIdA), "an identity policy alone must be sufficient for same-account SendMessage");

        // twin control, at the same instant: principal B still has zero grants and must
        // still be denied -- proves A's identity grant did not leak account-wide.
        var errBAfterA = await ClientError(() => sqsB.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = "b-still-denied" }));
        Ensure(
            errBAfterA.ErrorCode == "AccessDenied",
            $"principal A's identity grant must not affect principal B, which still has none; got {Py.Repr(errBAfterA)}");
        Ensure(errBAfterA.Message == DeniedMessage(arnB, queueArn), $"got {Py.Repr(errBAfterA)}");

        // leg B, negative: an account-wide AddPermission grant, with NO identity policy for
        // B, must NOT be sufficient by itself. Calibrated window per this run's OWN measured
        // positive latency (leg A): hold absence for >=3x that, with a floor so a near-instant
        // leg A grant (fast IAM propagation) still gets a meaningful observation window.
        var negativeWindowS = Math.Max(3.0 * legALatencyS, 15.0);
        var allowLabel = FidelityContext.UniqueName("AllowLabel");
        ctx.OnCleanup(() => Ignore(
            () => sqs.RemovePermissionAsync(new RemovePermissionRequest { QueueUrl = url, Label = allowLabel }),
            "AWS.SimpleQueueService.NonExistentQueue",
            "NoSuchEntity",
            "QueueDoesNotExist"));
        await sqs.AddPermissionAsync(new AddPermissionRequest
        {
            QueueUrl = url,
            Label = allowLabel,
            AWSAccountIds = [ownAccountId],
            Actions = ["SendMessage"],
        });
        var (stayedDenied, resourceOnlyCodes) = await AssertStaysDenied(sqsB, url, "resource-only-should-stay-denied", negativeWindowS, intervalS: 5);
        Ensure(stayedDenied, $"an AddPermission grant alone (no identity policy) must not grant access; observed codes={Py.Repr(resourceOnlyCodes)}");

        // leg B, restore: granting B the SAME identity policy A has -- the one remaining
        // variable, with the AddPermission grant untouched -- flips B to allowed. This
        // proves the earlier denial was the missing identity grant,
        // not a broken client, broken credentials, or a mistargeted queue ARN for B.
        await GrantIdentityPolicy(ctx, userB, "sqs:SendMessage", queueArn);
        var msgIdB = await PollSendUntilAllowed(sqsB, url, "identity-plus-resource-body", timeoutS: 120, intervalS: 3);
        Ensure(!string.IsNullOrEmpty(msgIdB), "adding the identity policy on top of the existing AddPermission grant must restore access");
    }

    /// <summary>
    /// The exact AccessDenied message real SQS returns for a SendMessage by a principal with no identity
    /// grant.
    /// </summary>
    private static string DeniedMessage(string userArn, string queueArn)
    {
        return $"User: {userArn} is not authorized to perform: sqs:sendmessage on resource: {queueArn} because no identity-based policy allows the sqs:sendmessage action";
    }

    /// <summary>
    /// Call fn(); return its botocore Error dict. An unexpected SUCCESS raises.
    /// </summary>
    private static async Task<AmazonServiceException> ClientError(Func<Task<SendMessageResponse>> fn)
    {
        SendMessageResponse result = default!;
        try
        {
            result = await fn();
        }
        catch (AmazonServiceException exc)
        {
            return exc;
        }

        throw Fail($"expected the call to be denied, but it SUCCEEDED and returned {Py.Repr(result)}");
    }

    private static async Task<(string, string, string)> CreateRestrictedIamUser(FidelityContext ctx)
    {
        var iam = ctx.Iam;
        var userName = FidelityContext.UniqueName("sim2real-sqs-restricted-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = userName, Tags = [new IamTag { Key = "sim2real", Value = Check }] });
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = userName }));
        var key = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = userName })).AccessKey;
        var accessKeyId = key.AccessKeyId;
        ctx.OnCleanup(() => iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = userName, AccessKeyId = accessKeyId }));
        return (userName, accessKeyId, key.SecretAccessKey);
    }

    private static async Task<string> GrantIdentityPolicy(FidelityContext ctx, string userName, string action, string resourceArn)
    {
        var iam = ctx.Iam;
        var policyName = FidelityContext.UniqueName("sim2real-sqs-allow-");
        await iam.PutUserPolicyAsync(new PutUserPolicyRequest
        {
            UserName = userName,
            PolicyName = policyName,
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = action, ["Resource"] = resourceArn }),
            }),
        });
        ctx.OnCleanup(() => Ignore(
            () => iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = userName, PolicyName = policyName }),
            "AWS.SimpleQueueService.NonExistentQueue",
            "NoSuchEntity",
            "QueueDoesNotExist"));
        return policyName;
    }

    private static async Task WaitForCredentialsActive(FidelityContext ctx, string accessKeyId, string secretAccessKey, double timeoutS = 60.0, double intervalS = 3.0)
    {
        var stsClient = ctx.StsClient(credentials: new BasicAWSCredentials(accessKeyId, secretAccessKey));
        var deadline = FidelityTime.Monotonic() + timeoutS;
        AmazonServiceException? lastExc = null;

        while (FidelityTime.Monotonic() < deadline)
        {
            try
            {
                await stsClient.GetCallerIdentityAsync(new GetCallerIdentityRequest());
                return;
            }
            catch (AmazonServiceException exc)
            {
                lastExc = exc;
                await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
            }
        }

        throw Fail($"IAM access key never became usable: {lastExc?.Message}");
    }

    /// <summary>
    /// Repeatedly probes SendMessage; returns (True, codes) if every attempt over the window was denied, or
    /// (False, codes) the moment one unexpectedly succeeds.
    /// </summary>
    private static async Task<(bool, List<string>)> AssertStaysDenied(AmazonSQSClient restrictedSqs, string url, string body, double timeoutS, double intervalS)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;
        List<string> codes = [];

        while (FidelityTime.Monotonic() < deadline)
        {
            var succeeded1 = false;
            try
            {
                await restrictedSqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = body });
                succeeded1 = true;
            }
            catch (AmazonServiceException exc)
            {
                var code = exc.ErrorCode;
                codes.Add(code);

                if (code != "AccessDenied")
                {
                    return (false, codes);
                }
            }

            if (succeeded1)
            {
                codes.Add("<succeeded>");
                return (false, codes);
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
        }

        return (true, codes);
    }

    private static async Task<string> PollSendUntilAllowed(AmazonSQSClient restrictedSqs, string url, string body, double timeoutS = 90.0, double intervalS = 3.0)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;
        string? lastCode = null;

        while (FidelityTime.Monotonic() < deadline)
        {
            try
            {
                return (await restrictedSqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = body })).MessageId;
            }
            catch (AmazonServiceException exc)
            {
                lastCode = exc.ErrorCode;
                await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
            }
        }

        throw Fail($"SendMessage never became allowed after grant; last code={lastCode}");
    }
}
