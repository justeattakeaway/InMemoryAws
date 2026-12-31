// Translated from behavioral/iam/check_list_attached_role_policies_denied_without_permission.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.list-attached-role-policies-denied-without-permission</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListAttachedRolePoliciesDeniedWithoutPermission
{
    private const string DenyAllArn = "arn:aws:iam::aws:policy/AWSDenyAll";
    private const string SessionName = "sim2real-batch09-denied";

    /// <summary>
    /// A principal with no IAM permissions is denied ListAttachedRolePolicies (AccessDenied) even though
    /// the target role and its attached policy genuinely exist; the same call succeeds for the admin caller
    /// (positive control), proving the denial is an authorization boundary and not a broken/missing target.
    /// </summary>
    [Test]
    [DisplayName("iam.list-attached-role-policies-denied-without-permission")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var sts = ctx.Sts;
        var accountId = (await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;

        var targetRole = FidelityContext.UniqueName("sim2real-batch09-target-role-");
        await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = targetRole,
            AssumeRolePolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Principal"] = new JsonObject { ["Service"] = "ec2.amazonaws.com" },
                    ["Action"] = "sts:AssumeRole",
                }),
            }),
        });
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = targetRole }));
        await iam.AttachRolePolicyAsync(new AttachRolePolicyRequest { RoleName = targetRole, PolicyArn = DenyAllArn });
        ctx.OnCleanup(() => iam.DetachRolePolicyAsync(new DetachRolePolicyRequest { RoleName = targetRole, PolicyArn = DenyAllArn }));

        // Positive control: the admin caller can see the attachment.
        var control = ((await iam.ListAttachedRolePoliciesAsync(new ListAttachedRolePoliciesRequest { RoleName = targetRole })).AttachedPolicies ?? []);
        Ensure(control.Count == 1 && control[0].PolicyArn == DenyAllArn, "len(control) == 1 and control[0]['PolicyArn'] == _DENY_ALL_ARN");

        // A bare role: trust policy only, zero permission policies attached.
        var callerRoleName = FidelityContext.UniqueName("sim2real-batch09-noperm-role-");
        var callerRoleArn = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = callerRoleName,
            AssumeRolePolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{accountId}:root" },
                    ["Action"] = "sts:AssumeRole",
                }),
            }),
        })).Role.Arn;
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = callerRoleName }));

        var restricted = await WaitForRestrictedClient(ctx, sts, callerRoleArn);

        // Freshly-issued temporary credentials can transiently be rejected as InvalidClientTokenId
        // while they replicate to the IAM control plane; poll past that transient window and require
        // the durable outcome to be AccessDenied.
        var (code, message) = (await PollForStableCode(
            () => restricted.ListAttachedRolePoliciesAsync(new ListAttachedRolePoliciesRequest { RoleName = targetRole }),
            transientCodes: ["InvalidClientTokenId"]))!.Value;
        Ensure(code == "AccessDenied", $"expected AccessDenied, got {code}");
        var sessionArn = $"arn:aws:sts::{accountId}:assumed-role/{callerRoleName}/{SessionName}";
        var expected = WithAuthorizationDetails(
            $"User: {sessionArn} is not authorized to perform: iam:ListAttachedRolePolicies on resource: role {targetRole} because no identity-based policy allows the iam:ListAttachedRolePolicies action",
            message);
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");

        // Restore: grant the identical caller the identical permission, then require the identical
        // call to succeed. Without this leg, "denied because zero permissions" is indistinguishable
        // from "denied unconditionally" -- a target that refuses every non-admin caller regardless of
        // its policies would already have passed everything above.
        var grantPolicyName = "sim2real-batch09-allow-list-attached";
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = callerRoleName,
            PolicyName = grantPolicyName,
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Action"] = "iam:ListAttachedRolePolicies",
                    ["Resource"] = "*",
                }),
            }),
        });
        ctx.OnCleanup(() => iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = callerRoleName, PolicyName = grantPolicyName }));

        var restored = await PollUntilAllowed(
            async () => ((await restricted.ListAttachedRolePoliciesAsync(new ListAttachedRolePoliciesRequest { RoleName = targetRole })).AttachedPolicies ?? []),
            BudgetS(ctx, 90.0),
            intervalS: 3.0);
        Ensure(
            restored.Count == 1 && restored[0].PolicyArn == DenyAllArn,
            $"expected the identical call to succeed once the caller is granted iam:ListAttachedRolePolicies, got {Py.Repr(restored)}");
    }

    /// <summary>
    /// A poll's timeout, bounded by the runner's remaining time so the poll fails with its own message.
    /// </summary>
    private static double BudgetS(FidelityContext ctx, double capS)
    {
        double? left = ctx.TimeLeftSeconds;
        return Math.Max(1.0, Math.Min(capS, (left ?? capS) - 5.0));
    }

    /// <summary>
    /// `(code, message)` of a call real AWS refuses; an unexpected success raises.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"real AWS refuses this call, but it succeeded and returned {Py.Repr(result)}");

    /// <summary>
    /// IAM's access-denied text: `base` followed by a pointer to the per-request authorization id, the one
    /// opaque token read back from the message; the console link names us-east-1.
    /// </summary>
    private static string WithAuthorizationDetails(string baseValue, string message)
    {
        var region = "us-east-1";
        var marker = "authorization id: ";
        var authId = !string.IsNullOrEmpty(message) && message.Contains(marker, StringComparison.Ordinal) ? Py.RSplit(message, marker, 1)[^1] : "<absent>";
        return $"{Py.Str(baseValue)}. Go to https://{region}.console.aws.amazon.com/iam/home?region={region}#/authorization-details/{authId} for complete details, or call the GetRequestAuthorizationDetails API with the following authorization id: {authId}";
    }

    /// <summary>
    /// `(code, message)` once the refusal code leaves `transient_codes`; raises on timeout.
    /// </summary>
    private static async Task<(string, string)?> PollForStableCode<T>(Func<Task<T>> fn, double timeoutS = 30.0, double intervalS = 2.0, List<string>? transientCodes = null)
    {
        transientCodes ??= [];
        var deadline = FidelityTime.Monotonic() + timeoutS;
        (string, string)? last = null;

        while (FidelityTime.Monotonic() < deadline)
        {
            last = await Error(fn);

            if (!transientCodes.Contains(last!.Value.Item1))
            {
                return last;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
        }

        throw Fail($"the refusal never left {Py.Repr(transientCodes)} within {timeoutS}s; last {Py.Repr(last)}");
    }

    /// <summary>
    /// AssumeRole against a just-created role can transiently 403 until the trust policy propagates.
    /// </summary>
    private static async Task<AmazonIdentityManagementServiceClient> WaitForRestrictedClient(FidelityContext ctx, AmazonSecurityTokenServiceClient sts, string roleArn, double timeoutS = 30.0, double intervalS = 2.0)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;
        string? lastCode = null;

        while (FidelityTime.Monotonic() < deadline)
        {
            try
            {
                var creds = (await sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = SessionName })).Credentials;
                return ctx.IamClient(credentials: creds);
            }
            catch (AmazonServiceException exc)
            {
                lastCode = exc.ErrorCode;
                await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
            }
        }

        throw Fail($"could not assume role {roleArn} within {timeoutS}s, last error: {lastCode}");
    }

    private static async Task<T> PollUntilAllowed<T>(Func<Task<T>> fn, double timeoutS = 30.0, double intervalS = 2.0)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;
        AmazonServiceException? lastExc = null;

        while (FidelityTime.Monotonic() < deadline)
        {
            try
            {
                return await fn();
            }
            catch (AmazonServiceException exc)
            {
                lastExc = exc;
                await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
            }
        }

        throw Fail($"expected the call to succeed within {timeoutS}s, last error: {lastExc?.Message}");
    }
}
