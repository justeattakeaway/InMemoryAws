// Translated from behavioral/sts/check_scoped_credentials_ignore_a_source_identity_sent_with_the_request.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.scoped-credentials-ignore-a-source-identity-sent-with-the-request</summary>
[Category("AwsEvaluationSuite")]
public sealed class ScopedCredentialsIgnoreASourceIdentitySentWithTheRequest
{
    private const string Check = "scoped-credentials-ignore-a-source-identity-sent-with-the-request";

    private const string PolicyName = "identity-conditioned-reads";

    // IAM may append a pointer to the request's authorization details, carrying a per-request id.
    private static readonly Regex Pointer = new Regex(@"\. Go to https://\S+/authorization-details/(?<id>[0-9a-z]+) for complete details, or call the GetRequestAuthorizationDetails API with the following authorization id: \k<id>$", RegexOptions.CultureInvariant);

    /// <summary>
    /// GetScopedCredentials never sets or changes a source identity: a SourceIdentity sent with the request
    /// is not applied, and the scoped session keeps the one set at AssumeRole, or none.
    /// </summary>
    [Test]
    [DisplayName("sts.scoped-credentials-ignore-a-source-identity-sent-with-the-request")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var sts = ctx.Sts;
        var role = FidelityContext.UniqueName("sim2real-behav-scoped-srcid-");
        var kept = FidelityContext.UniqueName("sim2real-kept-");
        var offered = FidelityContext.UniqueName("sim2real-offered-");

        JsonNode? trust = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{ctx.Account}:root" },
                ["Action"] = new JsonArray("sts:AssumeRole", "sts:SetSourceIdentity"),
            }),
        };
        var roleArn = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = role,
            AssumeRolePolicyDocument = Dumps(trust),
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Role.Arn;
        ctx.OnCleanup(Teardown(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = role }), "NoSuchEntity"));

        // GetRole answers only a session whose source identity is the one AssumeRole set;
        // ListRoleTags only one whose source identity is the value offered to GetScopedCredentials.
        JsonNode? grants = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(
                new JsonObject { ["Effect"] = "Allow", ["Action"] = "sts:GetScopedCredentials", ["Resource"] = "*" },
                new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Action"] = "iam:GetRole",
                    ["Resource"] = roleArn,
                    ["Condition"] = new JsonObject { ["StringEquals"] = new JsonObject { ["aws:SourceIdentity"] = kept } },
                },
                new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Action"] = "iam:ListRoleTags",
                    ["Resource"] = roleArn,
                    ["Condition"] = new JsonObject { ["StringEquals"] = new JsonObject { ["aws:SourceIdentity"] = offered } },
                }),
        };
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest { RoleName = role, PolicyName = PolicyName, PolicyDocument = Dumps(grants) });
        ctx.OnCleanup(Teardown(
            () => iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = role, PolicyName = PolicyName }),
            "NoSuchEntity"));

        var scope = Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Action"] = new JsonArray("iam:GetRole", "iam:ListRoleTags"),
                ["Resource"] = roleArn,
            }),
        });

        // A session that carries a source identity.
        var markedName = FidelityContext.UniqueName("sim2real-marked-");
        var marked = await OnceVisible(
            ctx,
            () => sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = markedName, SourceIdentity = kept }));
        Ensure(marked.SourceIdentity == kept, $"AssumeRole echoed SourceIdentity {Py.Repr(marked.SourceIdentity)}, expected the one sent");
        var scoped = await ScopeWithExtraSourceIdentity(ctx, marked.Credentials, offered, scope);
        Ensure(
            scoped.SourceIdentity == kept,
            $"GetScopedCredentials reported SourceIdentity {Py.Repr(scoped.SourceIdentity)}; expected the session's own {Py.Repr(kept)}, not the offered {Py.Repr(offered)}");
        var scopedIam = ctx.IamClient(credentials: scoped.Credentials);
        // The positive control: the identity set at AssumeRole still satisfies its condition.
        Role got = (await OnceVisible(ctx, () => scopedIam.GetRoleAsync(new GetRoleRequest { RoleName = role }))).Role;
        Ensure(got.Arn == roleArn, $"GetRole through the scoped session read {Py.Repr(got.Arn)}");
        var markedArn = $"arn:aws:sts::{ctx.Account}:assumed-role/{role}/{markedName}";
        var (code, message) = await Denial(() => scopedIam.ListRoleTagsAsync(new ListRoleTagsRequest { RoleName = role }));
        var expected = $"User: {markedArn} is not authorized to perform: iam:ListRoleTags on resource: role {role} because no identity-based policy allows the iam:ListRoleTags action";
        Ensure(
            (code, message) == ("AccessDenied", expected),
            $"ListRoleTags, granted only to the offered source identity, answered {Py.Repr(code)}: {Py.Repr(message)}");

        // A session with no source identity: the offered one is not set either.
        var plainName = FidelityContext.UniqueName("sim2real-plain-");
        var plain = await OnceVisible(ctx, () => sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = plainName }));
        Ensure(plain.SourceIdentity is null, $"AssumeRole without one returned {Py.Repr(plain.SourceIdentity)}");
        var unmarked = await ScopeWithExtraSourceIdentity(ctx, plain.Credentials, offered, scope);
        Ensure(
            unmarked.SourceIdentity is null,
            $"GetScopedCredentials set SourceIdentity {Py.Repr(unmarked.SourceIdentity)} on a session that had none");
        var unmarkedIam = ctx.IamClient(credentials: unmarked.Credentials);
        var plainArn = $"arn:aws:sts::{ctx.Account}:assumed-role/{role}/{plainName}";
        (code, message) = await Denial(() => unmarkedIam.ListRoleTagsAsync(new ListRoleTagsRequest { RoleName = role }));
        expected = $"User: {plainArn} is not authorized to perform: iam:ListRoleTags on resource: role {role} because no identity-based policy allows the iam:ListRoleTags action";
        Ensure(
            (code, message) == ("AccessDenied", expected),
            $"ListRoleTags from a session without a source identity answered {Py.Repr(code)}: {Py.Repr(message)}");
    }

    /// <summary>
    /// (code, message) of the refusal `call` raises, the message without the authorization pointer; an
    /// accepted call fails the check.
    /// </summary>
    private static async Task<(string Code, string Message)> Denial<T>(Func<Task<T>> call)
    {
        var (code, message) = await IamFidelity.Error(call, answer => $"the request was served instead of refused: {Py.Repr(answer)}");
        return (code, Pointer.Replace(message, ""));
    }

    /// <summary>
    /// `call()`, repeated with backoff while a just-written IAM grant still answers `code`.
    /// </summary>
    private static async Task<T> OnceVisible<T>(FidelityContext ctx, Func<Task<T>> call, string code = "AccessDenied", int attempts = 9)
    {
        var pause = 1.0;

        foreach (var n in Enumerable.Range(0, attempts))
        {
            try
            {
                return await call();
            }
            catch (AmazonServiceException exc)
            {
                double? left = ctx.TimeLeftSeconds;
                left = left ?? 600.0;

                if (exc.ErrorCode != code || n == attempts - 1 || left < pause + 45)
                {
                    throw;
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(pause));
            pause = Math.Min(pause * 2, 16.0);
        }

        throw Fail("unreachable");
    }

    /// <summary>
    /// GetScopedCredentials from `creds` with a SourceIdentity parameter added to the request.
    /// </summary>
    private static async Task<GetScopedCredentialsResponse> ScopeWithExtraSourceIdentity(FidelityContext ctx, Credentials creds, string injected, string policy)
    {
        var caller = ctx.StsClient(credentials: creds);

        caller.BeforeRequestEvent += (_, e) =>
            ((WebServiceRequestEventArgs)e).ParameterCollection["SourceIdentity"] = new StringParameterValue(injected);
        return await OnceVisible(ctx, () => caller.GetScopedCredentialsAsync(new GetScopedCredentialsRequest { Policy = policy }));
    }
}
