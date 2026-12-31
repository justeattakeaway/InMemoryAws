// Translated from behavioral/sts/check_scoped_credentials_ignore_session_tags_sent_with_the_request.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;
using StsTag = Amazon.SecurityToken.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.scoped-credentials-ignore-session-tags-sent-with-the-request</summary>
[Category("AwsEvaluationSuite")]
public sealed class ScopedCredentialsIgnoreSessionTagsSentWithTheRequest
{
    private const string Check = "scoped-credentials-ignore-session-tags-sent-with-the-request";

    private const string PolicyName = "tag-conditioned-reads";
    private const string TagKey = "project";

    // IAM may append a pointer to the request's authorization details, carrying a per-request id.
    private static readonly Regex Pointer = new Regex(@"\. Go to https://\S+/authorization-details/(?<id>[0-9a-z]+) for complete details, or call the GetRequestAuthorizationDetails API with the following authorization id: \k<id>$", RegexOptions.CultureInvariant);

    /// <summary>
    /// GetScopedCredentials cannot add or modify session tags: a tag sent with the request is not applied,
    /// and the scoped session keeps the tags set at AssumeRole, or none.
    /// </summary>
    [Test]
    [DisplayName("sts.scoped-credentials-ignore-session-tags-sent-with-the-request")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var sts = ctx.Sts;
        var role = FidelityContext.UniqueName("sim2real-behav-scoped-tags-");
        var kept = FidelityContext.UniqueName("kept-");
        var offered = FidelityContext.UniqueName("offered-");

        JsonNode? trust = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{ctx.Account}:root" },
                ["Action"] = new JsonArray("sts:AssumeRole", "sts:TagSession"),
            }),
        };
        var roleArn = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = role,
            AssumeRolePolicyDocument = Dumps(trust),
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Role.Arn;
        ctx.OnCleanup(Teardown(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = role }), "NoSuchEntity"));

        // GetRole answers only a session tagged with the value AssumeRole set; ListRoleTags only
        // one tagged with the value offered to GetScopedCredentials.
        var tagRef = $"aws:PrincipalTag/{TagKey}";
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
                    ["Condition"] = new JsonObject { ["StringEquals"] = new JsonObject { [tagRef] = kept } },
                },
                new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Action"] = "iam:ListRoleTags",
                    ["Resource"] = roleArn,
                    ["Condition"] = new JsonObject { ["StringEquals"] = new JsonObject { [tagRef] = offered } },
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

        // A session tagged at AssumeRole: the offered value does not replace the tag.
        var taggedName = FidelityContext.UniqueName("sim2real-tagged-");
        var tagged = await OnceVisible(
            ctx,
            () => sts.AssumeRoleAsync(new AssumeRoleRequest
            {
                RoleArn = roleArn,
                RoleSessionName = taggedName,
                Tags = [new StsTag { Key = TagKey, Value = kept }],
            }));
        var scoped = await ScopeWithExtraTag(ctx, tagged.Credentials, offered, scope);
        var scopedIam = ctx.IamClient(credentials: scoped.Credentials);
        // The positive control: the tag set at AssumeRole still satisfies its condition.
        Role got = (await OnceVisible(ctx, () => scopedIam.GetRoleAsync(new GetRoleRequest { RoleName = role }))).Role;
        Ensure(got.Arn == roleArn, $"GetRole through the scoped session read {Py.Repr(got.Arn)}");
        var taggedArn = $"arn:aws:sts::{ctx.Account}:assumed-role/{role}/{taggedName}";
        var (code, message) = await Denial(() => scopedIam.ListRoleTagsAsync(new ListRoleTagsRequest { RoleName = role }));
        Ensure(
            (code, message) == ("AccessDenied", NotAuthorized(taggedArn, role)),
            $"ListRoleTags, granted only to the offered tag value, answered {Py.Repr(code)}: {Py.Repr(message)}");

        // A session with no tags: the offered tag is not added either.
        var plainName = FidelityContext.UniqueName("sim2real-untagged-");
        var plain = await OnceVisible(ctx, () => sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = plainName }));
        var unmarked = await ScopeWithExtraTag(ctx, plain.Credentials, offered, scope);
        var unmarkedIam = ctx.IamClient(credentials: unmarked.Credentials);
        var plainArn = $"arn:aws:sts::{ctx.Account}:assumed-role/{role}/{plainName}";
        (code, message) = await Denial(() => unmarkedIam.ListRoleTagsAsync(new ListRoleTagsRequest { RoleName = role }));
        Ensure(
            (code, message) == ("AccessDenied", NotAuthorized(plainArn, role)),
            $"ListRoleTags from an untagged session answered {Py.Repr(code)}: {Py.Repr(message)}");
        (code, message) = await Denial(() => unmarkedIam.GetRoleAsync(new GetRoleRequest { RoleName = role }));
        var expected = NotAuthorized(plainArn, role).Replace("ListRoleTags", "GetRole", StringComparison.Ordinal);
        Ensure((code, message) == ("AccessDenied", expected), $"GetRole from an untagged session answered {Py.Repr(code)}: {Py.Repr(message)}");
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
    /// GetScopedCredentials from `creds` with a session tag `_TAG_KEY=value` added to the request.
    /// </summary>
    private static async Task<GetScopedCredentialsResponse> ScopeWithExtraTag(FidelityContext ctx, Credentials creds, string value, string policy)
    {
        var caller = ctx.StsClient(credentials: creds);

        caller.BeforeRequestEvent += (_, e) =>
        {
            var parameters = ((WebServiceRequestEventArgs)e).ParameterCollection;
            parameters["Tags.member.1.Key"] = new StringParameterValue(TagKey);
            parameters["Tags.member.1.Value"] = new StringParameterValue(value);
        };
        return await OnceVisible(ctx, () => caller.GetScopedCredentialsAsync(new GetScopedCredentialsRequest { Policy = policy }));
    }

    private static string NotAuthorized(string sessionArn, string role)
    {
        return $"User: {sessionArn} is not authorized to perform: iam:ListRoleTags on resource: role {role} because no identity-based policy allows the iam:ListRoleTags action";
    }
}
