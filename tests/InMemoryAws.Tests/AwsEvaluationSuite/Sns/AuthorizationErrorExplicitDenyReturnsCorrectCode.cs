// Translated from behavioral/sns/check_authorization_error_explicit_deny_returns_correct_code.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken.Model;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.authorization-error-explicit-deny-returns-correct-code</summary>
[Category("AwsEvaluationSuite")]
public sealed class AuthorizationErrorExplicitDenyReturnsCorrectCode
{
    private const string Policy = "sns-sandbox-status-allow-and-deny";

    /// <summary>
    /// An explicit Deny beside an explicit Allow refuses sns:GetSMSSandboxAccountStatus with
    /// AuthorizationErrorException and the exact message, while the same user's allowed
    /// sts:GetCallerIdentity and the caller's identical SNS call succeed.
    /// </summary>
    [Test]
    [DisplayName("sns.authorization-error-explicit-deny-returns-correct-code")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var snsAdmin = ctx.Sns;

        var userName = FidelityContext.UniqueName("sim2real-behav-sns-deny-");

        var userArn = (await iam.CreateUserAsync(new CreateUserRequest { UserName = userName })).User.Arn;
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = userName }));

        await iam.PutUserPolicyAsync(new PutUserPolicyRequest
        {
            UserName = userName,
            PolicyName = Policy,
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(
                    new JsonObject { ["Effect"] = "Allow", ["Action"] = "sts:GetCallerIdentity", ["Resource"] = "*" },
                    new JsonObject { ["Effect"] = "Allow", ["Action"] = "sns:GetSMSSandboxAccountStatus", ["Resource"] = "*" },
                    new JsonObject { ["Effect"] = "Deny", ["Action"] = "sns:GetSMSSandboxAccountStatus", ["Resource"] = "*" }),
            }),
        });
        ctx.OnCleanup(() => iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = userName, PolicyName = Policy }));

        var key = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = userName })).AccessKey;
        ctx.OnCleanup(() => iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = userName, AccessKeyId = key.AccessKeyId }));

        var userCreds = new BasicAWSCredentials(key.AccessKeyId, key.SecretAccessKey);
        var asUserSns = ctx.SnsClient(credentials: userCreds);
        var asUserSts = ctx.StsClient(credentials: userCreds);

        // A new access key takes time to propagate; this rules out an unpropagated key below.
        var live = await Poll(
            () => Probe(() => asUserSts.GetCallerIdentityAsync(new GetCallerIdentityRequest())),
            r => r.Item1 == "UNEXPECTED_SUCCESS",
            timeoutS: 90.0,
            intervalS: 2.0,
            description: "the new key/policy becomes live for sts:GetCallerIdentity");
        Ensure(
            live.Item1 == "UNEXPECTED_SUCCESS",
            $"the identity's own Allow for sts:GetCallerIdentity must succeed once the key propagates, or nothing below is interpretable; got {Py.Repr(live.Item1)}");

        // The refusal names the caller and the account-wide SNS resource of the region.
        var partition = userArn.Split(":").ToList()[1];
        var account = userArn.Split(":").ToList()[4];
        var expectedMessage = $"User: {userArn} is not authorized to perform: SNS:GetSMSSandboxAccountStatus on resource: arn:{partition}:sns:{ctx.Region}:{account}:* with an explicit deny in an identity-based policy";

        // Sampled repeatedly so a single transient reading is not taken as the steady state.
        foreach (var _ in Enumerable.Range(0, 3))
        {
            var denied = await Poll(
                () => Probe(() => asUserSns.GetSMSSandboxAccountStatusAsync(new GetSMSSandboxAccountStatusRequest())),
                r => r.Item1 != "UNEXPECTED_SUCCESS",
                timeoutS: 60.0,
                intervalS: 2.0,
                description: "the explicit Deny (despite the sibling Allow) refuses the real signed call");
            Ensure(
                denied.Item1 == "AuthorizationError",
                $"a policy carrying both an explicit Allow and an explicit Deny for sns:GetSMSSandboxAccountStatus must refuse the real signed call with exactly AuthorizationErrorException, never a generic 403 or InternalErrorException; got {Py.Repr(denied.Item1)}");
            Ensure(Py.Equal(denied.Item3, expectedMessage), $"unexpected AuthorizationError message for the explicit Deny: {Py.Repr(denied.Item3)}");
            var adminResp = await snsAdmin.GetSMSSandboxAccountStatusAsync(new GetSMSSandboxAccountStatusRequest());
            Ensure(
                adminResp.IsInSandbox! is not null,
                $"the unrestricted identity's identical call must keep succeeding with a boolean IsInSandbox at the same moment the restricted identity is refused; got {Py.Repr(adminResp)}");
        }
    }

    private static async Task<(string, T?, string?)> Probe<T>(Func<Task<T>> op)
        where T : class
    {
        try
        {
            var resp = await op();
            return ("UNEXPECTED_SUCCESS", resp, null);
        }
        catch (AmazonServiceException e)
        {
            return (e.ErrorCode, null, e.Message);
        }
    }

    private static async Task<T> Poll<T>(Func<Task<T>> probe, Func<T, bool> predicate, double timeoutS, double intervalS, string description)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;
        var last = await probe();

        while (!predicate(last))
        {
            if (FidelityTime.Monotonic() >= deadline)
            {
                throw Fail($"{description} not reached within {timeoutS}s; last observation {Py.Repr(last)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
            last = await probe();
        }

        return last;
    }
}
