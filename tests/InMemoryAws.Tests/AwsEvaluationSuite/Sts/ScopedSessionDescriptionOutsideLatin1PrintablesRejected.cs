// Translated from behavioral/sts/check_scoped_session_description_outside_latin1_printables_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.scoped-session-description-outside-latin1-printables-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ScopedSessionDescriptionOutsideLatin1PrintablesRejected
{
    private const string Check = "scoped-session-description-outside-latin1-printables-rejected";

    private const string PolicyName = "scoped-credentials-and-identity";

    /// <summary>
    /// GetScopedCredentials accepts a ScopedSessionDescription of tab and the printable ASCII and Latin-1
    /// characters, and refuses DEL, the no-break space and anything past U+00FF with a ValidationError; the
    /// accepted call returns credentials that act as the same role session.
    /// </summary>
    [Test]
    [DisplayName("sts.scoped-session-description-outside-latin1-printables-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var sts = ctx.Sts;
        var role = FidelityContext.UniqueName("sim2real-scoped-desc-");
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
        var roleArn = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = role,
            AssumeRolePolicyDocument = Dumps(trust),
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Role.Arn;
        ctx.OnCleanup(Teardown(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = role }), "NoSuchEntity"));

        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = role,
            PolicyName = PolicyName,
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Action"] = new JsonArray("sts:GetScopedCredentials", "sts:GetCallerIdentity"),
                    ["Resource"] = "*",
                }),
            }),
        });
        ctx.OnCleanup(Teardown(
            () => iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = role, PolicyName = PolicyName }),
            "NoSuchEntity"));

        var session = "described-scope";
        var asRole = ClientFor(ctx, await Assume(sts, roleArn, session));
        var sessionArn = $"arn:aws:sts::{ctx.Account}:assumed-role/{role}/{session}";

        // Legal neighbour: tab, printable ASCII and the top and bottom of the Latin-1 printables.
        var legal = "nightly\texport ~ caf\u00e9 \u00a1 \u00ff";
        var issued = await Scoped(asRole, legal)();
        var arn = issued.SessionInfo.Arn;
        Ensure(arn == sessionArn, $"SessionInfo.Arn was {Py.Repr(arn)}, expected the calling session's");
        var scopedWho = (await ClientFor(ctx, issued.Credentials).GetCallerIdentityAsync(new GetCallerIdentityRequest())).Arn;
        Ensure(scopedWho == sessionArn, $"the scoped credentials act as {Py.Repr(scopedWho)}");

        // Each refused value with the form STS echoes it in: a DEL comes back as U+FFFD.
        var refused = (("nightly\u007fexport", "nightly\ufffdexport"), ("nightly\u00a0export", "nightly\u00a0export"), ("nightly \u0100 export", "nightly \u0100 export"));

        foreach (var (bad, echoed) in new[] { refused.Item1, refused.Item2, refused.Item3 })
        {
            var got = await Refusal(Scoped(asRole, bad));
            var expected = ("ValidationError", $"1 validation error detected: Value '{echoed}' at 'scopedSessionDescription' failed to satisfy constraint: Member must satisfy regular expression pattern: [\\u0009\\u000A\\u000D\\u0020-\\u007E\\u00A1-\\u00FF]*");
            Ensure(got == expected, $"description {Py.Repr(bad)} answered {Py.Repr(got)}, expected {Py.Repr(expected)}");
        }

        // The refusals did not spoil the session: the legal description is still accepted.
        var again = (await Scoped(asRole, legal)()).SessionInfo.Arn;
        Ensure(again == sessionArn, $"after the refusals the legal call returned {Py.Repr(again)}");
    }

    /// <summary>
    /// (code, message) of a refused call; a call that succeeds raises.
    /// </summary>
    private static Task<(string Code, string Message)> Refusal<T>(Func<Task<T>> call) =>
        IamFidelity.Error(call, answer => $"the call was expected to be refused but succeeded: {Py.Repr(answer)}");

    private static AmazonSecurityTokenServiceClient ClientFor(FidelityContext ctx, Credentials creds)
    {
        return ctx.StsClient(credentials: creds);
    }

    /// <summary>
    /// Assume the new role, waiting out IAM propagation with a bounded AccessDenied retry.
    /// </summary>
    private static async Task<Credentials> Assume(AmazonSecurityTokenServiceClient sts, string roleArn, string session)
    {
        foreach (var attempt in Enumerable.Range(0, 10))
        {
            try
            {
                return (await sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = session, DurationSeconds = 3600 })).Credentials;
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "AccessDenied" || attempt == 9)
                {
                    throw;
                }

                await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(Math.Pow(2, attempt), 8)));
            }
        }

        throw Fail("unreachable");
    }

    private static Func<Task<GetScopedCredentialsResponse>> Scoped(AmazonSecurityTokenServiceClient asRole, string description)
    {
        return () => asRole.GetScopedCredentialsAsync(new GetScopedCredentialsRequest
        {
            DurationSeconds = 900,
            ScopedSessionDescription = description,
        });
    }
}
