// Translated from behavioral/iam/check_creator_boundary_condition_create_user_without_required_boundary_denied.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.creator-boundary-condition-create-user-without-required-boundary-denied</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreatorBoundaryConditionCreateUserWithoutRequiredBoundaryDenied
{
    private const string Check = "creator-boundary-condition-create-user-without-required-boundary-denied";

    private static readonly List<Tag> Label = [new Tag { Key = "sim2real", Value = Check }];

    private static readonly Regex Pointer = new Regex(@"\. Go to (?<link>\S+) for complete details, or call the GetRequestAuthorizationDetails API with the following authorization id: (?<authz>[0-9a-z]{16,64})\Z", RegexOptions.CultureInvariant);

    /// <summary>
    /// A creator whose own permissions boundary allows iam:CreateUser only with a named boundary is refused
    /// AccessDenied when it omits that boundary: no user appears, and the same request carrying the named
    /// boundary then creates the user.
    /// </summary>
    [Test]
    [DisplayName("iam.creator-boundary-condition-create-user-without-required-boundary-denied")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var path = $"/{FidelityContext.UniqueName("sim2real-cbd-")}/";

        // The boundary every created user must carry; its own content is irrelevant to the claim.
        var required = await ManagedPolicy(
            ctx,
            iam,
            "sim2real-cbd-req-",
            new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "sts:GetCallerIdentity", ["Resource"] = "*" }));
        // The creator's own boundary: CreateUser passes it only when the request names `required`.
        var creatorCeiling = await ManagedPolicy(
            ctx,
            iam,
            "sim2real-cbd-ceil-",
            new JsonArray(
                new JsonObject
                {
                    ["Sid"] = "CreateOnlyBoundedUsers",
                    ["Effect"] = "Allow",
                    ["Action"] = "iam:CreateUser",
                    ["Resource"] = "*",
                    ["Condition"] = new JsonObject { ["StringEquals"] = new JsonObject { ["iam:PermissionsBoundary"] = required } },
                },
                new JsonObject
                {
                    ["Sid"] = "TagNewUsers",
                    ["Effect"] = "Allow",
                    ["Action"] = new JsonArray("iam:TagUser", "iam:ListUserTags"),
                    ["Resource"] = "*",
                }));

        var creator = FidelityContext.UniqueName("sim2real-cbd-creator-");
        var made = await iam.CreateUserAsync(new CreateUserRequest { UserName = creator, PermissionsBoundary = creatorCeiling, Tags = Label });
        ctx.OnCleanup(() => DropUser(iam, creator));
        var creatorArn = made.User.Arn;
        Ensure(
            Py.FullMatch($@"arn:[^:]+:iam::{ctx.Account}:user/{Regex.Escape(creator)}", creatorArn).Success,
            $"CreateUser returned Arn {Py.Repr(creatorArn)}");
        var partition = creatorArn.Split(":").ToList()[1];

        // The identity policy grants CreateUser under the path with no condition at all, so the only
        // statement that can refuse a request lacking the boundary is the creator's own boundary.
        await iam.PutUserPolicyAsync(new PutUserPolicyRequest
        {
            UserName = creator,
            PolicyName = "sim2real-cbd-grant",
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(
                    new JsonObject
                    {
                        ["Effect"] = "Allow",
                        ["Action"] = "iam:CreateUser",
                        ["Resource"] = $"arn:{partition}:iam::{ctx.Account}:user{path}*",
                    },
                    new JsonObject { ["Effect"] = "Allow", ["Action"] = new JsonArray("iam:TagUser", "iam:ListUserTags"), ["Resource"] = "*" }),
            }),
        });
        ctx.OnCleanup(Teardown(
            () => iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = creator, PolicyName = "sim2real-cbd-grant" }),
            "NoSuchEntity"));
        var key = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = creator })).AccessKey;
        ctx.OnCleanup(Teardown(
            () => iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = creator, AccessKeyId = key.AccessKeyId }),
            "NoSuchEntity"));
        var asCreator = ctx.IamClient(credentials: new BasicAWSCredentials(key.AccessKeyId, key.SecretAccessKey));

        var bounded = FidelityContext.UniqueName("sim2real-cbd-ok-");
        var unbounded = FidelityContext.UniqueName("sim2real-cbd-none-");

        foreach (var name in new[] { bounded, unbounded })
        {
            ctx.OnCleanup(() => DropUser(iam, name));
        }

        // Positive control: the request that names the required boundary goes through.
        await WhenEffective(
            () => asCreator.CreateUserAsync(new CreateUserRequest { UserName = bounded, Path = path, PermissionsBoundary = required, Tags = Label }),
            ctx,
            "the creator's new key and policies");
        var control = await ReadUser(iam, bounded);
        var controlBoundary = control.PermissionsBoundary.PermissionsBoundaryArn;
        Ensure(controlBoundary == required, $"the control user carries boundary {Py.Repr(controlBoundary)}, expected {Py.Repr(required)}");

        // Break one thing: the same request without PermissionsBoundary.
        var (code, message) = await Refusal(() => KeyLag(() => asCreator.CreateUserAsync(new CreateUserRequest
        {
            UserName = unbounded,
            Path = path,
            Tags = Label,
        })));
        var head = $"User: {creatorArn} is not authorized to perform: iam:CreateUser on resource: arn:{partition}:iam::{ctx.Account}:user{path}{unbounded} because no permissions boundary allows the iam:CreateUser action";
        Ensure(code == "AccessDenied", $"CreateUser without the required boundary answered {Py.Repr(code)}");
        var expected = head + AuthzPointer(message);
        Ensure((code, message) == ("AccessDenied", expected), $"CreateUser without the required boundary answered {Py.Repr((code, message))}");

        var absent = await Refusal(() => iam.GetUserAsync(new GetUserRequest { UserName = unbounded }));
        Ensure(
            absent == ("NoSuchEntity", $"The user with name {unbounded} cannot be found."),
            $"the refused user should not exist; GetUser answered {Py.Repr(absent)}");

        // Restore: the identical name with the required boundary is accepted.
        await KeyLag(() => asCreator.CreateUserAsync(new CreateUserRequest
        {
            UserName = unbounded,
            Path = path,
            PermissionsBoundary = required,
            Tags = Label,
        }));
        var restored = await ReadUser(iam, unbounded);
        var restoredBoundary = restored.PermissionsBoundary.PermissionsBoundaryArn;
        Ensure(
            (restored.Path, restoredBoundary) == (path, required),
            $"the restored user reads path {Py.Repr(restored.Path)} and boundary {Py.Repr(restoredBoundary)}");
    }

    /// <summary>
    /// (code, message) of a call expected to be refused; an accepted call raises.
    /// </summary>
    private static Task<(string Code, string Message)> Refusal<T>(Func<Task<T>> call) =>
        IamFidelity.Error(call, answer => $"the call was expected to be refused but was accepted: {Py.Repr(answer)}");

    /// <summary>
    /// The pointer IAM appends to a denial, checked by structure: an https IAM console page whose fragment
    /// names the same authorization id the text ends with.
    /// </summary>
    private static string AuthzPointer(string message)
    {
        var found = Py.Search(Pointer, message ?? "");
        Ensure(found.Success, $"the denial does not end with an authorization pointer: {Py.Repr(message)}");
        var authz = found.Groups["authz"].Value;
        var link = new Uri(found.Groups["link"].Value);
        var host = link.Host;
        var page = (link.Scheme, host.Split('.').ElementAtOrDefault(1), link.AbsolutePath, link.Fragment);
        Ensure(
            page == ("https", "console", "/iam/home", $"#/authorization-details/{authz}"),
            $"the denial's authorization link is {Py.Repr(found.Groups["link"].Value)}");
        Ensure(
            link.Query == $"?region={host.Split('.')[0]}",
            $"the authorization link's region does not match its console host: {Py.Repr(found.Groups["link"].Value)}");
        return $". Go to {found.Groups["link"].Value} for complete details, or call the GetRequestAuthorizationDetails API with the following authorization id: {authz}";
    }

    /// <summary>
    /// Retry `call` while a fresh key or policy has not reached IAM's readers yet (bounded).
    /// </summary>
    private static async Task<T> WhenEffective<T>(Func<Task<T>> call, FidelityContext ctx, string waitingOn)
    {
        double? left = ctx.TimeLeftSeconds;
        var deadline = FidelityTime.Monotonic() + (left is null ? 120.0 : Math.Max(10.0, Math.Min(120.0, left!.Value - 90.0)));
        var pause = 1.0;

        foreach (var _ in Enumerable.Range(0, 10))
        {
            try
            {
                return await call();
            }
            catch (AmazonServiceException exc)
            {
                var code = exc.ErrorCode;

                if (code is not ("InvalidClientTokenId" or "AccessDenied") || FidelityTime.Monotonic() > deadline)
                {
                    throw;
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(pause));
            pause = Math.Min(pause * 2, 16.0);
        }

        throw Fail($"{Py.Str(waitingOn)} never took effect within 10 attempts");
    }

    private static async Task<string> ManagedPolicy(FidelityContext ctx, AmazonIdentityManagementServiceClient iam, string stem, JsonNode? statements)
    {
        var name = FidelityContext.UniqueName(stem);
        var arn = (await iam.CreatePolicyAsync(new CreatePolicyRequest
        {
            PolicyName = name,
            PolicyDocument = Dumps(new JsonObject { ["Version"] = "2012-10-17", ["Statement"] = statements?.DeepClone() }),
            Tags = Label,
        })).Policy.Arn;
        ctx.OnCleanup(Teardown(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = arn }), "NoSuchEntity"));
        Ensure(Py.FullMatch($@"arn:[^:]+:iam::{ctx.Account}:policy/{Regex.Escape(name)}", arn).Success, $"CreatePolicy returned Arn {Py.Repr(arn)}");
        return arn;
    }

    /// <summary>
    /// GetUser for a user just created, retried while the new user is not yet readable.
    /// </summary>
    private static async Task<User> ReadUser(AmazonIdentityManagementServiceClient iam, string name)
    {
        foreach (var attempt in Enumerable.Range(0, 10))
        {
            try
            {
                return (await iam.GetUserAsync(new GetUserRequest { UserName = name })).User;
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "NoSuchEntity" || attempt == 9)
                {
                    throw;
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(Math.Pow(2.0, attempt), 8.0)));
        }

        throw Fail($"user {Py.Repr(name)} never became readable");
    }

    private static async Task DropUser(AmazonIdentityManagementServiceClient iam, string name)
    {
        try
        {
            await iam.DeleteUserAsync(new DeleteUserRequest { UserName = name });
        }
        catch (AmazonServiceException exc)
        {
            if (exc.ErrorCode != "NoSuchEntity")
            {
                throw;
            }
        }
    }

    /// <summary>
    /// `call()`, retried a bounded number of times while IAM still reports the new key unknown or denies
    /// without naming a reason, as it does before the caller's policies have settled.
    /// </summary>
    private static async Task<T> KeyLag<T>(Func<Task<T>> call)
    {
        foreach (var attempt in Enumerable.Range(0, 10))
        {
            try
            {
                return await call();
            }
            catch (AmazonServiceException exc)
            {
                var err = exc;
                var unsettled = err.ErrorCode == "InvalidClientTokenId" || (err.ErrorCode == "AccessDenied" && !err.Message.Contains(" because ", StringComparison.Ordinal));

                if (!unsettled || attempt == 9)
                {
                    throw;
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(Math.Pow(2.0, attempt), 16.0)));
        }

        throw Fail("the new access key was never accepted");
    }
}
