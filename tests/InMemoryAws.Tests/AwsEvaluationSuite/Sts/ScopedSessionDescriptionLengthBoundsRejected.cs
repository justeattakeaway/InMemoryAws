// Translated from behavioral/sts/check_scoped_session_description_length_bounds_rejected.py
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

/// <summary>sts.scoped-session-description-length-bounds-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ScopedSessionDescriptionLengthBoundsRejected
{
    private const string Check = "scoped-session-description-length-bounds-rejected";

    private const string RolePolicy = "scope-down-only";

    /// <summary>
    /// GetScopedCredentials takes a ScopedSessionDescription of 2 to 256 characters: both bounds issue
    /// credentials that act as the same session, and 1 or 257 characters is a ValidationError naming the
    /// bound broken.
    /// </summary>
    [Test]
    [DisplayName("sts.scoped-session-description-length-bounds-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var sts = ctx.Sts;
        var role = FidelityContext.UniqueName("sim2real-scoped-len-");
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
            PolicyName = RolePolicy,
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "sts:GetScopedCredentials", ["Resource"] = "*" }),
            }),
        });
        ctx.OnCleanup(Teardown(
            () => iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = role, PolicyName = RolePolicy }),
            "NoSuchEntity"));

        var session = "length-bounds";
        var creds = await Assume(sts, roleArn, session);
        // botocore checks the minimum length itself; switch that off so the request reaches STS.
        var asRole = ctx.StsClient(credentials: creds);
        var sessionArn = $"arn:aws:sts::{ctx.Account}:assumed-role/{role}/{session}";

        foreach (var accepted in new[] { "ok", new string('d', 256) })
        {
            var issued = await Fresh(() => asRole.GetScopedCredentialsAsync(new GetScopedCredentialsRequest
            {
                DurationSeconds = 900,
                ScopedSessionDescription = accepted,
            }));
            var arn = issued.SessionInfo.Arn;
            Ensure(arn == sessionArn, $"a {accepted.Length}-character description issued a session {Py.Repr(arn)}");
            var scoped = issued.Credentials;
            var spender = ctx.StsClient(credentials: scoped);
            string who = (await Fresh(() => spender.GetCallerIdentityAsync(new GetCallerIdentityRequest()))).Arn;
            Ensure(who == sessionArn, $"credentials issued for a {accepted.Length}-character description act as {Py.Repr(who)}");
        }

        var refused = (("d", "Member must have length greater than or equal to 2"), (new string('d', 257), "Member must have length less than or equal to 256"));

        foreach (var (bad, bound) in new[] { refused.Item1, refused.Item2 })
        {
            var got = await Refusal(() => asRole.GetScopedCredentialsAsync(new GetScopedCredentialsRequest
            {
                DurationSeconds = 900,
                ScopedSessionDescription = bad,
            }));
            var expected = ("ValidationError", $"1 validation error detected: Value '{bad}' at 'scopedSessionDescription' failed to satisfy constraint: {bound}");
            Ensure(got == expected, $"a {bad.Length}-character description answered {Py.Repr(got)}, expected {Py.Repr(expected)}");
        }
    }

    /// <summary>
    /// (code, message) of a refused call; a call that succeeds raises.
    /// </summary>
    private static Task<(string Code, string Message)> Refusal<T>(Func<Task<T>> call) =>
        IamFidelity.Error(call, answer => $"the call was expected to be refused but succeeded: {Py.Repr(answer)}");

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

    /// <summary>
    /// `call()` with freshly issued credentials, retried on a bounded InvalidClientTokenId.
    /// </summary>
    private static async Task<T> Fresh<T>(Func<Task<T>> call)
    {
        foreach (var attempt in Enumerable.Range(0, 8))
        {
            try
            {
                return await call();
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "InvalidClientTokenId" || attempt == 7)
                {
                    throw;
                }

                await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(Math.Pow(2, attempt), 8)));
            }
        }

        throw Fail("unreachable");
    }
}
