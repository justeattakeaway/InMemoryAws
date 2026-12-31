// Translated from behavioral/iam/check_get_role_outside_the_callers_grant_hides_whether_the_role_exists_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.get-role-outside-the-callers-grant-hides-whether-the-role-exists-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetRoleOutsideTheCallersGrantHidesWhetherTheRoleExistsRejected
{
    private const string Check = "get-role-outside-the-callers-grant-hides-whether-the-role-exists-rejected";

    private static readonly string Trust = Dumps(new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject
        {
            ["Effect"] = "Allow",
            ["Principal"] = new JsonObject { ["Service"] = "ec2.amazonaws.com" },
            ["Action"] = "sts:AssumeRole",
        }),
    });

    // A denial may end with a pointer to its authorization details, which names a per-request id.
    private static readonly Regex Pointer = new Regex(@"\. Go to \S+ for complete details, or call the GetRequestAuthorizationDetails API with the following authorization id: \S+$", RegexOptions.CultureInvariant);

    /// <summary>
    /// A caller granted GetRole on role/&lt;prefix&gt;* reads a missing name under the prefix as
    /// NoSuchEntity, but outside the grant gets the same AccessDenied for a missing and an existing role,
    /// so a refused caller learns nothing about which roles exist.
    /// </summary>
    [Test]
    [DisplayName("iam.get-role-outside-the-callers-grant-hides-whether-the-role-exists-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var prefix = FidelityContext.UniqueName("sim2real-grole-");
        var granted = $"{prefix}-live";
        var missingInside = $"{prefix}-absent";
        var elsewhere = FidelityContext.UniqueName("sim2real-grole-other-");
        var missingOutside = FidelityContext.UniqueName("sim2real-grole-none-");
        var caller = $"{prefix}-caller";

        foreach (var name in new[] { granted, elsewhere })
        {
            await iam.CreateRoleAsync(new CreateRoleRequest
            {
                RoleName = name,
                AssumeRolePolicyDocument = Trust,
                Tags = [new Tag { Key = "sim2real", Value = Check }],
            });
            ctx.OnCleanup(Teardown(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = name }), "NoSuchEntity"));
        }

        await iam.CreateUserAsync(new CreateUserRequest { UserName = caller, Tags = [new Tag { Key = "sim2real", Value = Check }] });
        ctx.OnCleanup(Teardown(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = caller }), "NoSuchEntity"));
        await iam.PutUserPolicyAsync(new PutUserPolicyRequest
        {
            UserName = caller,
            PolicyName = "read-prefixed-roles",
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Action"] = "iam:GetRole",
                    ["Resource"] = $"arn:aws:iam::{ctx.Account}:role/{prefix}*",
                }),
            }),
        });
        ctx.OnCleanup(Teardown(
            () => iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = caller, PolicyName = "read-prefixed-roles" }),
            "NoSuchEntity"));
        var key = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = caller })).AccessKey;
        var keyId = key.AccessKeyId;
        ctx.OnCleanup(Teardown(
            () => iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = caller, AccessKeyId = keyId }),
            "NoSuchEntity"));
        var signed = ctx.IamClient(credentials: new BasicAWSCredentials(keyId, key.SecretAccessKey));

        var role = await Settled(
            ctx,
            async () => (await signed.GetRoleAsync(new GetRoleRequest { RoleName = granted })).Role,
            90,
            "GetRole on the role inside the grant");
        Ensure(role.RoleName == granted, $"the signed GetRole returned RoleName {Py.Repr(role.RoleName)}");

        var got = await Refusal(() => signed.GetRoleAsync(new GetRoleRequest { RoleName = missingInside }));
        Ensure(
            got == ("NoSuchEntity", $"The role with name {missingInside} cannot be found."),
            $"GetRole on a missing name inside the grant gave {Py.Repr(got)}");

        (string, string) Denied(string name)
        {
            return ("AccessDenied", $"User: arn:aws:iam::{ctx.Account}:user/{caller} is not authorized to perform: iam:GetRole on resource: role {name} because no identity-based policy allows the iam:GetRole action");
        }

        got = await Refusal(() => signed.GetRoleAsync(new GetRoleRequest { RoleName = missingOutside }));
        Ensure(got == Denied(missingOutside), $"GetRole on a missing name outside the grant gave {Py.Repr(got)}");
        got = await Refusal(() => signed.GetRoleAsync(new GetRoleRequest { RoleName = elsewhere }));
        Ensure(got == Denied(elsewhere), $"GetRole on an existing role outside the grant gave {Py.Repr(got)}");

        // The account's own principal still reads the role the caller was refused.
        var seen = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = elsewhere })).Role;
        Ensure(seen.RoleName == elsewhere, $"GetRole as the account read {Py.Repr(seen.RoleName)}");

        await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = granted });

        // ("gone", message) once GetRole answers NoSuchEntity, else ("readable", the role).
        async Task<(string, object?)> AfterDelete()
        {
            try
            {
                return ("readable", (await signed.GetRoleAsync(new GetRoleRequest { RoleName = granted })).Role);
            }
            catch (AmazonServiceException exc)
            {
                var code = exc.ErrorCode;

                if (code == "NoSuchEntity")
                {
                    return ("gone", exc.Message);
                }

                if (code == "InvalidClientTokenId")
                {
                    return ("key-unknown", code);
                }

                throw;
            }
        }

        var deadline = FidelityTime.Monotonic() + Left(ctx, 60);

        object? message = null;
        string state = "";
        while (true)
        {
            (state, message) = await AfterDelete();

            if (state == "gone" || FidelityTime.Monotonic() >= deadline)
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1.0));
        }

        Ensure(state == "gone", $"GetRole still served the deleted role at the bound: {Py.Repr(message)}");
        Ensure(
            Py.Equal(message, $"The role with name {granted} cannot be found."),
            $"GetRole on the deleted role inside the grant answered {Py.Repr(message)}");
    }

    /// <summary>
    /// (code, message) `fn` is refused with, minus any details pointer; success raises. An unrecognised-key
    /// answer is retried a few times, since it speaks of the key's propagation.
    /// </summary>
    private static async Task<(string, string)> Refusal<T>(Func<Task<T>> fn)
    {
        foreach (var attempt in Enumerable.Range(0, 8))
        {
            T answer = default!;
            try
            {
                answer = await fn();
            }
            catch (AmazonServiceException exc)
            {
                var err = exc;

                if (err.ErrorCode == "InvalidClientTokenId" && attempt < 7)
                {
                    await FidelityTime.Delay(TimeSpan.FromSeconds(1.5));
                    continue;
                }

                return (err.ErrorCode, Pointer.Replace(err.Message, ""));
            }

            throw Fail($"expected a refusal, the call answered {Py.Repr(answer)}");
        }

        throw Fail("unreachable: the last attempt returns or throws");
    }

    private static double Left(FidelityContext ctx, double capS)
    {
        double? left = ctx.TimeLeftSeconds;
        return left is null ? capS : Math.Max(1.0, Math.Min(capS, left!.Value - 10.0));
    }

    /// <summary>
    /// `fn()`'s result once it succeeds `streak` times running; a new key or grant can be honoured by one
    /// request and refused by the next while it propagates. Raises at the bound.
    /// </summary>
    private static async Task<T> Settled<T>(FidelityContext ctx, Func<Task<T>> fn, double capS, string what, int streak = 3)
    {
        var deadline = FidelityTime.Monotonic() + Left(ctx, capS);
        var nap = 1.0;
        var runOf = 0;
        T last = default!;

        while (true)
        {
            try
            {
                last = await fn();
                runOf += 1;

                if (runOf >= streak)
                {
                    return last;
                }

                nap = 1.0;
            }
            catch (AmazonServiceException exc)
            {
                var code = exc.ErrorCode;

                if (code is not ("InvalidClientTokenId" or "AccessDenied"))
                {
                    throw;
                }

                runOf = 0;

                if (FidelityTime.Monotonic() >= deadline)
                {
                    throw new FidelityAssertionException($"{what} still refused with {Py.Repr(code)} at the bound", exc);
                }

                nap = Math.Min(nap * 1.5, 2.0);
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(nap));
        }
    }
}
