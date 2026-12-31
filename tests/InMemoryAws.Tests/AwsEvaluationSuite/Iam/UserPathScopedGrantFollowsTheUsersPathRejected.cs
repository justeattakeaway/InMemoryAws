// Translated from behavioral/iam/check_user_path_scoped_grant_follows_the_users_path_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.user-path-scoped-grant-follows-the-users-path-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UserPathScopedGrantFollowsTheUsersPathRejected
{
    private const string Check = "user-path-scoped-grant-follows-the-users-path-rejected";

    // A denial may end with a pointer to its authorization details, which names a per-request id.
    private static readonly Regex DetailsTail = new Regex(@"\. Go to \S+ for complete details, or call the GetRequestAuthorizationDetails API with the following authorization id: \S+$", RegexOptions.CultureInvariant);

    /// <summary>
    /// A grant on user/&lt;path&gt;/* admits GetUser on a user created under that path and refuses one
    /// under a sibling path; moving the user out of the path withdraws the grant, moving it back restores
    /// it. Reference: https://docs.aws.amazon.com/IAM/latest/UserGuide/reference_identifiers.html
    /// </summary>
    [Test]
    [DisplayName("iam.user-path-scoped-grant-follows-the-users-path-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var baseValue = FidelityContext.UniqueName("sim2real-upath-");
        var grantedPath = $"/{baseValue}/";
        // Shares the granted path as a string prefix but not as a path segment.
        var siblingPath = $"/{baseValue}x/";
        var inside = $"{baseValue}-in";
        var outside = $"{baseValue}-out";
        var callerName = $"{baseValue}-caller";
        var grant = $"arn:aws:iam::{ctx.Account}:user{grantedPath}*";

        foreach (var (user, path) in new[] { (inside, grantedPath), (outside, siblingPath) })
        {
            var made = (await iam.CreateUserAsync(new CreateUserRequest
            {
                UserName = user,
                Path = path,
                Tags = [new Tag { Key = "sim2real", Value = Check }],
            })).User;
            ctx.OnCleanup(Teardown(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = user }), "NoSuchEntity"));
            Ensure(made.Path == path, $"CreateUser stored Path {Py.Repr(made.Path)}, sent {Py.Repr(path)}");
            var wantArn = $"arn:aws:iam::{ctx.Account}:user{path}{user}";
            Ensure(made.Arn == wantArn, $"CreateUser ARN {Py.Repr(made.Arn)}, expected {Py.Repr(wantArn)}");
        }

        var signed = await Caller(ctx, iam, callerName, new JsonObject { ["Effect"] = "Allow", ["Action"] = "iam:GetUser", ["Resource"] = grant });

        // A new key or grant can be honoured by one request and refused by the next while it
        // propagates, so the grant counts as in force only after three admitted reads in a row.
        var streak = new Dictionary<string, int> { ["n"] = 0 };

        async Task<(bool, object?)?> AdmittedThrice()
        {
            var (ok, outValue) = (await ReadAs(signed, inside))!.Value;
            streak["n"] = ok ? streak["n"] + 1 : 0;
            return (streak["n"] >= 3, outValue);
        }

        var seen = (User)(await Until(ctx, AdmittedThrice, 90, "the path grant admitting GetUser on the user inside the path"))!;
        Ensure(
            (seen.UserName, seen.Path) == (inside, grantedPath),
            $"the signed GetUser returned {Py.Repr((seen.UserName, seen.Path))}");

        string Denial(string user)
        {
            return $"User: arn:aws:iam::{ctx.Account}:user/{callerName} is not authorized to perform: iam:GetUser on resource: user {user} because no identity-based policy allows the iam:GetUser action";
        }

        var got = await Refused(() => signed.GetUserAsync(new GetUserRequest { UserName = outside }));
        Ensure(got == ("AccessDenied", Denial(outside)), $"GetUser on the user under the sibling path gave {Py.Repr(got)}");

        await iam.UpdateUserAsync(new UpdateUserRequest { UserName = inside, NewPath = siblingPath });
        var moved = (await iam.GetUserAsync(new GetUserRequest { UserName = inside })).User;
        Ensure(moved.Path == siblingPath, $"after UpdateUser NewPath, GetUser Path is {Py.Repr(moved.Path)}");

        async Task<(bool, object?)?> RefusedNow()
        {
            var (ok, outValue) = (await ReadAs(signed, inside))!.Value;
            return (!ok && outValue is ValueTuple<string, string> refusal && refusal.Item1 == "AccessDenied", outValue);
        }

        got = (ValueTuple<string, string>)(await Until(ctx, RefusedNow, 90, "GetUser refused once the user left the granted path"))!;
        Ensure(got == ("AccessDenied", Denial(inside)), $"GetUser on the user moved out of the path gave {Py.Repr(got)}");

        await iam.UpdateUserAsync(new UpdateUserRequest { UserName = inside, NewPath = grantedPath });
        var back = await Until(ctx, () => ReadAs(signed, inside), 90, "GetUser admitted again once the user returned to the granted path");
        Ensure(((User)back!).Path == grantedPath, $"the restored user reads Path {Py.Repr(((User)back!).Path)}");
    }

    /// <summary>
    /// The denial's own wording, without the per-request authorization-details pointer.
    /// </summary>
    private static string Decision(string message)
    {
        return DetailsTail.Replace(message, "");
    }

    /// <summary>
    /// (code, message) of the ClientError `fn` raises; a success raises AssertionError. A key not yet known
    /// everywhere is retried a few times: that answer is about the key.
    /// </summary>
    private static async Task<(string, string)> Refused<T>(Func<Task<T>> fn)
    {
        foreach (var attempt in Enumerable.Range(0, 8))
        {
            T outValue = default!;
            try
            {
                outValue = await fn();
            }
            catch (AmazonServiceException exc)
            {
                var err = exc;

                if (err.ErrorCode == "InvalidClientTokenId" && attempt < 7)
                {
                    await FidelityTime.Delay(TimeSpan.FromSeconds(1.5));
                    continue;
                }

                return (err.ErrorCode, Decision(err.Message));
            }

            throw Fail($"the call was expected to be refused but returned {Py.Repr(outValue)}");
        }

        throw Fail("unreachable");
    }

    /// <summary>
    /// `cap_s` cut to the runner's remaining time less a margin, so a wait fails on its own.
    /// </summary>
    private static double Window(FidelityContext ctx, double capS)
    {
        double? left = ctx.TimeLeftSeconds;
        return left is null ? capS : Math.Max(1.0, Math.Min(capS, left!.Value - 10.0));
    }

    /// <summary>
    /// `probe()` until it returns a truthy value, backing off from 1 s; raises naming `what`.
    /// </summary>
    private static async Task<object?> Until(FidelityContext ctx, Func<Task<(bool, object?)?>> probe, double capS, string what)
    {
        var deadline = FidelityTime.Monotonic() + Window(ctx, capS);
        var pause = 1.0;
        (bool, object?)? last = null;

        while (true)
        {
            last = await probe();

            if (last!.Value.Item1)
            {
                return last!.Value.Item2;
            }

            if (FidelityTime.Monotonic() >= deadline)
            {
                throw Fail($"{what} not observed in time; last outcome {Py.Repr(last!.Value.Item2)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(pause));
            pause = Math.Min(pause * 1.5, 2.0);
        }
    }

    /// <summary>
    /// A user holding only `statement` inline, and an IAM client signed with its new key.
    /// </summary>
    private static async Task<AmazonIdentityManagementServiceClient> Caller(FidelityContext ctx, AmazonIdentityManagementServiceClient iam, string name, JsonNode? statement)
    {
        await iam.CreateUserAsync(new CreateUserRequest { UserName = name, Tags = [new Tag { Key = "sim2real", Value = Check }] });
        ctx.OnCleanup(Teardown(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = name }), "NoSuchEntity"));
        await iam.PutUserPolicyAsync(new PutUserPolicyRequest
        {
            UserName = name,
            PolicyName = "path-grant",
            PolicyDocument = Dumps(new JsonObject { ["Version"] = "2012-10-17", ["Statement"] = new JsonArray((JsonNode?)statement?.DeepClone()) }),
        });
        ctx.OnCleanup(Teardown(
            () => iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = name, PolicyName = "path-grant" }),
            "NoSuchEntity"));
        var key = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = name })).AccessKey;
        var keyId = key.AccessKeyId;
        ctx.OnCleanup(Teardown(() => iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = name, AccessKeyId = keyId }), "NoSuchEntity"));
        return ctx.IamClient(credentials: new BasicAWSCredentials(keyId, key.SecretAccessKey));
    }

    /// <summary>
    /// (True, User) when the signed GetUser is allowed, else (False, (code, message)).
    /// </summary>
    private static async Task<(bool, object?)?> ReadAs(AmazonIdentityManagementServiceClient client, string user)
    {
        try
        {
            return (true, (await client.GetUserAsync(new GetUserRequest { UserName = user })).User);
        }
        catch (AmazonServiceException exc)
        {
            var err = exc;

            if (err.ErrorCode is "InvalidClientTokenId" or "AccessDenied")
            {
                return (false, (err.ErrorCode, Decision(err.Message)));
            }

            throw;
        }
    }
}
