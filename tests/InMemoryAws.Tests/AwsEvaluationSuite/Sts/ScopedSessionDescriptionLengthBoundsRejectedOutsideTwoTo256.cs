// Translated from behavioral/sts/check_scoped_session_description_length_bounds_rejected_outside_two_to_256.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.scoped-session-description-length-bounds-rejected-outside-two-to-256</summary>
[Category("AwsEvaluationSuite")]
public sealed class ScopedSessionDescriptionLengthBoundsRejectedOutsideTwoTo256
{
    // A field, not a literal: the SDK's analyzer refuses the literal.
    private static readonly string RefusedScopedSessionDescription = "o";

    private const string Check = "scoped-session-description-length-bounds-rejected-outside-two-to-256";

    private static readonly string Scope = Dumps(new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject
        {
            ["Effect"] = "Allow",
            ["Action"] = new JsonArray((JsonNode?)"sts:GetCallerIdentity"),
            ["Resource"] = "*",
        }),
    });

    /// <summary>
    /// GetScopedCredentials refuses a ScopedSessionDescription of 1 or 257 characters with a
    /// ValidationError naming the bound, and issues credentials for 2 and for 256 characters. Reference:
    /// https://docs.aws.amazon.com/STS/latest/APIReference/API_GetScopedCredentials.html
    /// </summary>
    [Test]
    [DisplayName("sts.scoped-session-description-length-bounds-rejected-outside-two-to-256")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var sts = ctx.Sts;
        var name = FidelityContext.UniqueName("sim2real-scope-len-");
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
            RoleName = name,
            AssumeRolePolicyDocument = Dumps(trust),
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Role.Arn;

        async Task Drop(string? role = null)
        {
            role ??= name;
            try
            {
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

        JsonNode? allowed = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Action"] = new JsonArray("sts:GetScopedCredentials", "sts:GetCallerIdentity"),
                ["Resource"] = "*",
            }),
        };
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest { RoleName = name, PolicyName = "length-probe", PolicyDocument = Dumps(allowed) });

        async Task DropPolicy(string? role = null)
        {
            role ??= name;
            try
            {
                await iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = role, PolicyName = "length-probe" });
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "NoSuchEntity")
                {
                    throw;
                }
            }
        }

        ctx.OnCleanup(() => DropPolicy());

        var sessionName = FidelityContext.UniqueName("sim2real-len-");
        var started = await UntilGranted(ctx, () => sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = sessionName }));
        var creds = started.Credentials;
        // The SDK checks the minimum length itself; turn that off so the service sees the value.
        var session = ctx.StsClient(credentials: creds);

        var shortest = await UntilGranted(
            ctx,
            () => session.GetScopedCredentialsAsync(new GetScopedCredentialsRequest { Policy = Scope, ScopedSessionDescription = "ok" }));
        Ensure(shortest.ScopedPoliciesCount == 1, $"2-character ScopedPoliciesCount {Py.Repr(shortest.ScopedPoliciesCount)}");
        var longest = await session.GetScopedCredentialsAsync(new GetScopedCredentialsRequest
        {
            Policy = Scope,
            ScopedSessionDescription = new string('d', 256),
        });
        Ensure(longest.ScopedPoliciesCount == 1, $"256-character ScopedPoliciesCount {Py.Repr(longest.ScopedPoliciesCount)}");
        Ensure(longest.SessionInfo.Arn == started.AssumedRoleUser.Arn, "SessionInfo.Arn changed");

        var got = await Rejection(() => session.GetScopedCredentialsAsync(new GetScopedCredentialsRequest
        {
            Policy = Scope,
            ScopedSessionDescription = RefusedScopedSessionDescription,
        }));
        var want = ("ValidationError", "1 validation error detected: Value 'o' at 'scopedSessionDescription' failed to satisfy constraint: Member must have length greater than or equal to 2");
        Ensure(got == want, $"a 1-character description gave {Py.Repr(got)}, expected {Py.Repr(want)}");

        var tooLong = new string('d', 257);
        got = await Rejection(() => session.GetScopedCredentialsAsync(new GetScopedCredentialsRequest
        {
            Policy = Scope,
            ScopedSessionDescription = tooLong,
        }));
        want = ("ValidationError", $"1 validation error detected: Value '{tooLong}' at 'scopedSessionDescription' failed to satisfy constraint: Member must have length less than or equal to 256");
        Ensure(got == want, $"a 257-character description gave {Py.Repr(got)}, expected {Py.Repr(want)}");

        // The refusals left the session able to issue again at the upper bound.
        var after = await session.GetScopedCredentialsAsync(new GetScopedCredentialsRequest
        {
            Policy = Scope,
            ScopedSessionDescription = new string('d', 256),
        });
        var issued = new HashSet<string> { shortest.Credentials.AccessKeyId, longest.Credentials.AccessKeyId, after.Credentials.AccessKeyId };
        Ensure(issued.Count == 3, $"three issues returned {issued.Count} distinct access keys");
    }

    /// <summary>
    /// The error code and message `call` raises; raises itself if the call is accepted.
    /// </summary>
    private static Task<(string Code, string Message)> Rejection(Func<Task<GetScopedCredentialsResponse>> call) =>
        IamFidelity.Error(call, answer => $"accepted instead of refused, ScopedPoliciesCount {Py.Repr(answer.ScopedPoliciesCount)}");

    /// <summary>
    /// `call`, re-sent while IAM still reports AccessDenied for a role or grant made moments ago.
    /// </summary>
    private static async Task<T> UntilGranted<T>(FidelityContext ctx, Func<Task<T>> call, int attempts = 8)
    {
        var delay = 1.0;

        foreach (var attempt in Enumerable.Range(0, attempts))
        {
            try
            {
                return await call();
            }
            catch (AmazonServiceException exc)
            {
                double? left = ctx.TimeLeftSeconds;
                left = left ?? 300.0;

                if (exc.ErrorCode != "AccessDenied" || attempt == attempts - 1 || left < delay + 45)
                {
                    throw;
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(delay));
            delay = Math.Min(delay * 2, 16.0);
        }

        throw Fail("unreachable");
    }
}
