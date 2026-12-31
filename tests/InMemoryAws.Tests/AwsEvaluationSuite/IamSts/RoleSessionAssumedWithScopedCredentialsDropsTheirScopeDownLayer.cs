// Translated from behavioral/iam__sts/check_role_session_assumed_with_scoped_credentials_drops_their_scope_down_layer.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.IamSts;

/// <summary>iam__sts.role-session-assumed-with-scoped-credentials-drops-their-scope-down-layer</summary>
[Category("AwsEvaluationSuite")]
public sealed class RoleSessionAssumedWithScopedCredentialsDropsTheirScopeDownLayer
{
    private const string Check = "role-session-assumed-with-scoped-credentials-drops-their-scope-down-layer";

    /// <summary>
    /// Scoped credentials whose layer allows only sts:AssumeRole cannot read a role, yet the role session
    /// they assume can, because a scope-down layer is not carried into a new role session. Reference:
    /// https://docs.aws.amazon.com/IAM/latest/UserGuide/id_credentials_temp_control-access_getscopedcredentials.html
    /// </summary>
    [Test]
    [DisplayName("iam__sts.role-session-assumed-with-scoped-credentials-drops-their-scope-down-layer")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var sts = ctx.Sts;

        var callerArn = (await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Arn;
        var caller = Py.FullMatch($@"arn:(aws[a-z-]*):(?:iam|sts)::{ctx.Account}:\S+", callerArn);
        Ensure(caller.Success, $"the caller ARN has length {callerArn.Length} and is not an IAM or STS ARN of this account");
        var trust = Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:{caller.Groups[1].Value}:iam::{ctx.Account}:root" },
                ["Action"] = "sts:AssumeRole",
            }),
        });

        async Task<(string, string)> MakeRole(string prefix)
        {
            var name = FidelityContext.UniqueName(prefix);
            var arn = (await iam.CreateRoleAsync(new CreateRoleRequest
            {
                RoleName = name,
                AssumeRolePolicyDocument = trust,
                Tags = [new IamTag { Key = "sim2real", Value = Check }],
            })).Role.Arn;
            Ensure(
                Py.FullMatch($@"arn:aws[a-z-]*:iam::{ctx.Account}:role/{Regex.Escape(name)}", arn).Success,
                $"the role ARN has length {arn.Length} and does not name the role created");

            async Task Drop(string? role = null)
            {
                role ??= name;
                try
                {
                    await foreach (var page in iam.Paginators.ListRolePolicies(new ListRolePoliciesRequest { RoleName = role }).Responses)
                    {
                        foreach (var policy in (page.PolicyNames ?? []))
                        {
                            await iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = role, PolicyName = policy });
                        }
                    }

                    await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = role });
                }
                catch (AmazonServiceException exc)
                {
                    if (exc.ErrorCode != "NoSuchEntity")
                    {
                        throw;
                    }
                }
            }

            ctx.OnCleanup(() => Drop());
            return (name, arn);
        }

        var (worker, workerArn) = await MakeRole("sim2real-xsvc-wrk-");
        var (helper, helperArn) = await MakeRole("sim2real-xsvc-hlp-");
        JsonNode? readBoth = new JsonObject { ["Effect"] = "Allow", ["Action"] = "iam:GetRole", ["Resource"] = new JsonArray(workerArn, helperArn) };
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = worker,
            PolicyName = "worker",
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(
                    readBoth?.DeepClone(),
                    new JsonObject { ["Effect"] = "Allow", ["Action"] = "sts:GetScopedCredentials", ["Resource"] = "*" },
                    new JsonObject { ["Effect"] = "Allow", ["Action"] = "sts:AssumeRole", ["Resource"] = helperArn }),
            }),
        });
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = helper,
            PolicyName = "helper",
            PolicyDocument = Dumps(new JsonObject { ["Version"] = "2012-10-17", ["Statement"] = new JsonArray((JsonNode?)readBoth?.DeepClone()) }),
        });

        var session = await UntilOk(
            ctx,
            () => sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = workerArn, RoleSessionName = "worker", DurationSeconds = 1800 }),
            ["AccessDenied"]);
        var sessionArn = session.AssumedRoleUser.Arn;
        Ensure(
            Py.FullMatch($@"arn:aws[a-z-]*:sts::{ctx.Account}:assumed-role/{Regex.Escape(worker)}/worker", sessionArn).Success,
            $"the worker session ARN has length {sessionArn.Length} and names another role");
        var sessionIam = ctx.IamClient(credentials: session.Credentials);
        // Positive control: the role session itself reads the role, once its inline policy applies.
        var own = await UntilOk(
            ctx,
            () => sessionIam.GetRoleAsync(new GetRoleRequest { RoleName = worker }),
            ["AccessDenied", "InvalidClientTokenId"]);
        Ensure(own.Role.Arn == workerArn, "GetRole with the role session returned another role");

        var layer = Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "sts:AssumeRole", ["Resource"] = helperArn }),
        });
        var scoped = await ctx.StsClient(credentials: session.Credentials).GetScopedCredentialsAsync(new GetScopedCredentialsRequest
        {
            Policy = layer,
        });
        Ensure(scoped.ScopedPoliciesCount == 1, $"ScopedPoliciesCount {Py.Repr(scoped.ScopedPoliciesCount)}");
        var scopedCreds = scoped.Credentials;
        await UntilOk(
            ctx,
            () => ctx.StsClient(credentials: scopedCreds).GetCallerIdentityAsync(new GetCallerIdentityRequest()),
            ["InvalidClientTokenId"]);

        var (code, message) = await SettledRefusal(
            ctx,
            () => ctx.IamClient(credentials: scopedCreds).GetRoleAsync(new GetRoleRequest { RoleName = worker }));
        Ensure(
            (code, message) == ("AccessDenied", SessionLayerDenial(message, sessionArn, worker)),
            $"GetRole with credentials whose layer allows only sts:AssumeRole gave {Py.Repr(code)}: {Py.Repr(message)}");

        var hop = await ctx.StsClient(credentials: scopedCreds).AssumeRoleAsync(new AssumeRoleRequest
        {
            RoleArn = helperArn,
            RoleSessionName = "from-scoped",
            DurationSeconds = 900,
        });
        var hopArn = hop.AssumedRoleUser.Arn;
        Ensure(
            Py.FullMatch($@"arn:aws[a-z-]*:sts::{ctx.Account}:assumed-role/{Regex.Escape(helper)}/from-scoped", hopArn).Success,
            $"the assumed session ARN has length {hopArn.Length} and names another role");
        var hopSts = ctx.StsClient(credentials: hop.Credentials);
        var who = await UntilOk(ctx, () => hopSts.GetCallerIdentityAsync(new GetCallerIdentityRequest()), ["InvalidClientTokenId"]);
        Ensure(who.Arn == hopArn, "the new role session authenticates as another principal");

        // The layer that refused GetRole above does not follow the credentials into the new session.
        var hopIam = ctx.IamClient(credentials: hop.Credentials);

        foreach (var (name, arn) in new[] { (worker, workerArn), (helper, helperArn) })
        {
            var read = await UntilOk(ctx, () => hopIam.GetRoleAsync(new GetRoleRequest { RoleName = name }), ["InvalidClientTokenId"]);
            Ensure(read.Role.Arn == arn, $"GetRole of {name} with the session assumed from scoped credentials returned another role");
        }

        // The scoped credentials stay narrowed after the hop.
        (code, message) = await Refusal(() => ctx.IamClient(credentials: scopedCreds).GetRoleAsync(new GetRoleRequest { RoleName = helper }));
        Ensure(
            (code, message) == ("AccessDenied", SessionLayerDenial(message, sessionArn, helper)),
            $"GetRole of the helper role with the scoped credentials gave {Py.Repr(code)}: {Py.Repr(message)}");
    }

    /// <summary>
    /// (code, message) of the ClientError `fn` raises; a success is an assertion failure.
    /// </summary>
    private static Task<(string Code, string Message)> Refusal<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, outValue => $"the call was expected to be refused and returned {Py.Repr(outValue)}");

    /// <summary>
    /// `_refusal(fn)`, asked again with backoff while IAM does not yet accept the new credentials.
    /// </summary>
    private static async Task<(string, string)> SettledRefusal(FidelityContext ctx, Func<Task<GetRoleResponse>> fn)
    {
        var pause = 1.0;

        string message = "";
        string code = "";
        foreach (var _ in Enumerable.Range(0, 8))
        {
            (code, message) = await Refusal(fn);
            double? remaining = ctx.TimeLeftSeconds;

            if (code != "InvalidClientTokenId" || (remaining is not null && remaining < pause + 45))
            {
                return (code, message);
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(pause));
            pause = Math.Min(pause * 2, 15.0);
        }

        return (code, message);
    }

    /// <summary>
    /// The GetRole denial a scope-down layer causes; only the console link and the authorization id AWS
    /// mints per request are read back from `message`.
    /// </summary>
    private static string SessionLayerDenial(string message, string sessionArn, string role)
    {
        var tail = Py.Search(@" Go to (\S+) for complete details, or call the GetRequestAuthorizationDetails API with the following authorization id: (\S+)$", message);
        var (link, auth) = tail.Success ? (tail.Groups[1].Value, tail.Groups[2].Value) : ("<missing>", "<missing>");
        return $"User: {sessionArn} is not authorized to perform: iam:GetRole on resource: role {role} because no session policy allows the iam:GetRole action. Go to {link} for complete details, or call the GetRequestAuthorizationDetails API with the following authorization id: {auth}";
    }

    /// <summary>
    /// `fn()` retried with backoff while it raises one of `codes`, for a role or key still propagating.
    /// </summary>
    private static async Task<T> UntilOk<T>(FidelityContext ctx, Func<Task<T>> fn, string[] codes, int attempts = 9)
    {
        var pause = 1.0;

        foreach (var n in Enumerable.Range(0, attempts))
        {
            try
            {
                return await fn();
            }
            catch (AmazonServiceException exc)
            {
                double? remaining = ctx.TimeLeftSeconds;
                var shortValue = remaining is not null && remaining < pause + 45;

                if (!codes.Contains(exc.ErrorCode) || n == attempts - 1 || shortValue)
                {
                    throw;
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(pause));
            pause = Math.Min(pause * 2, 15.0);
        }

        throw Fail("retry loop exited without a result");
    }
}
