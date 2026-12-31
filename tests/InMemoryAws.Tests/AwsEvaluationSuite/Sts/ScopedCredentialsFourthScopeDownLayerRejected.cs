// Translated from behavioral/sts/check_scoped_credentials_fourth_scope_down_layer_rejected.py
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

/// <summary>sts.scoped-credentials-fourth-scope-down-layer-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ScopedCredentialsFourthScopeDownLayerRejected
{
    private const string Check = "scoped-credentials-fourth-scope-down-layer-rejected";

    private static readonly string Layer = Dumps(new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject
        {
            ["Effect"] = "Allow",
            ["Action"] = new JsonArray("sts:GetScopedCredentials", "sts:GetCallerIdentity"),
            ["Resource"] = "*",
        }),
    });

    /// <summary>
    /// A session scoped down three times by GetScopedCredentials is refused a fourth Policy layer, while a
    /// duration-only call on it and a third layer from its parent are still issued. Reference:
    /// https://docs.aws.amazon.com/STS/latest/APIReference/API_GetScopedCredentials.html
    /// </summary>
    [Test]
    [DisplayName("sts.scoped-credentials-fourth-scope-down-layer-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var sts = ctx.Sts;
        var roleName = FidelityContext.UniqueName("sim2real-scope-layers-");
        var trust = Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{ctx.Account}:root" },
                ["Action"] = "sts:AssumeRole",
            }),
        });
        var roleArn = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            AssumeRolePolicyDocument = trust,
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Role.Arn;

        async Task UnmakeRole(string? name = null)
        {
            name ??= roleName;
            try
            {
                await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = name });
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "NoSuchEntity")
                {
                    throw;
                }
            }
        }

        ctx.OnCleanup(() => UnmakeRole());

        await iam.PutRolePolicyAsync(new PutRolePolicyRequest { RoleName = roleName, PolicyName = "layering", PolicyDocument = Layer });

        async Task UnmakePolicy(string? name = null)
        {
            name ??= roleName;
            try
            {
                await iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = name, PolicyName = "layering" });
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "NoSuchEntity")
                {
                    throw;
                }
            }
        }

        ctx.OnCleanup(() => UnmakePolicy());

        var sessionName = FidelityContext.UniqueName("sim2real-layers-");
        var baseValue = await AwaitGrant(ctx, () => sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = sessionName }));
        var identity = baseValue.AssumedRoleUser.Arn;

        var first = await AwaitGrant(
            ctx,
            () => Client(ctx, baseValue.Credentials).GetScopedCredentialsAsync(new GetScopedCredentialsRequest { Policy = Layer }));
        var second = await Client(ctx, first.Credentials).GetScopedCredentialsAsync(new GetScopedCredentialsRequest { Policy = Layer });
        var third = await Client(ctx, second.Credentials).GetScopedCredentialsAsync(new GetScopedCredentialsRequest { Policy = Layer });
        var counts = new[] { first, second, third }.Select(r => r.ScopedPoliciesCount!.Value).ToList();
        Ensure(counts.SequenceEqual([1, 2, 3]), $"three nested layers counted {Py.Repr(counts)}");
        var capped = Client(ctx, third.Credentials);
        Ensure((await capped.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Arn == identity, "three layers changed the session's identity");

        var got = await RefusedWith(() => capped.GetScopedCredentialsAsync(new GetScopedCredentialsRequest { Policy = Layer }));
        var want = ("ValidationError", "Credentials have reached the maximum scope down limit and cannot be scoped down further.", 400);
        Ensure(got == want, $"a fourth layer gave {Py.Repr(got)}, expected {Py.Repr(want)}");

        // Without a Policy no layer is appended, so the capped session still narrows its lifetime.
        var shorter = await capped.GetScopedCredentialsAsync(new GetScopedCredentialsRequest { DurationSeconds = 900 });
        Ensure(shorter.ScopedPoliciesCount == 3, $"a duration-only call counts {Py.Repr(shorter.ScopedPoliciesCount)}");
        Ensure(shorter.SessionInfo.Arn == identity, "SessionInfo.Arn changed on the capped session");

        // Legal neighbour: the third layer's parent still adds one, so the refusal is the count alone.
        var sibling = await Client(ctx, second.Credentials).GetScopedCredentialsAsync(new GetScopedCredentialsRequest { Policy = Layer });
        Ensure(sibling.ScopedPoliciesCount == 3, $"a second third layer counts {Py.Repr(sibling.ScopedPoliciesCount)}");
        var again = await RefusedWith(() => Client(ctx, sibling.Credentials).GetScopedCredentialsAsync(new GetScopedCredentialsRequest
        {
            Policy = Layer,
        }));
        Ensure(again == want, $"a fourth layer on the sibling gave {Py.Repr(again)}, expected {Py.Repr(want)}");
    }

    /// <summary>
    /// Code, message and status of the refusal `call` raises; issued credentials fail the check.
    /// </summary>
    private static async Task<(string, string, int)> RefusedWith(Func<Task<GetScopedCredentialsResponse>> call)
    {
        GetScopedCredentialsResponse answer = default!;
        try
        {
            answer = await call();
        }
        catch (AmazonServiceException exc)
        {
            var err = exc;
            return (err.ErrorCode, err.Message, (int)exc.StatusCode);
        }

        throw Fail($"another layer was issued: ScopedPoliciesCount {Py.Repr(answer.ScopedPoliciesCount)}");
    }

    /// <summary>
    /// `call` repeated with backoff while AccessDenied shows a fresh role or grant is not live yet.
    /// </summary>
    private static async Task<T> AwaitGrant<T>(FidelityContext ctx, Func<Task<T>> call, int attempts = 8)
    {
        var nap = 1.0;

        foreach (var attempt in Enumerable.Range(0, attempts))
        {
            try
            {
                return await call();
            }
            catch (AmazonServiceException exc)
            {
                double? spare = ctx.TimeLeftSeconds;
                spare = spare ?? 300.0;

                if (exc.ErrorCode != "AccessDenied" || attempt == attempts - 1 || spare < nap + 45)
                {
                    throw;
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(nap));
            nap = Math.Min(nap * 2, 16.0);
        }

        throw Fail("unreachable");
    }

    private static AmazonSecurityTokenServiceClient Client(FidelityContext ctx, Credentials creds)
    {
        return ctx.StsClient(credentials: creds);
    }
}
