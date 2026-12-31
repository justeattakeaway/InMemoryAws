// Translated from behavioral/iam/check_entity_name_length_and_charset_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.entity-name-length-and-charset-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class EntityNameLengthAndCharsetRejected
{
    // A field, not a literal: the SDK's analyzer misreads the pattern a path must match.
    private static readonly string EntityPath = "/sim2real-behav/";

    private static readonly string AllowS3List = Dumps(new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "s3:ListBucket", ["Resource"] = "*" }),
    });

    // Fixed name/path length and character limits from the IAM Smithy model (shape constraints,
    // NOT adjustable account quotas).
    // userNameType  length 1..64,  pattern ^[\w+=,.@-]+$
    private const int MaxUserName = 64;
    // groupNameType length 1..128, pattern ^[\w+=,.@-]+$
    private const int MaxGroupName = 128;
    // policyNameType length 1..128
    private const int MaxPolicyName = 128;
    // pathType      length 1..512, must start and end with '/'
    private const int MaxPath = 512;
    // outside the ^[\w+=,.@-]+$ character class
    private const string BadNameChars = "/#!";

    // The two halves of userNameType are enforced at DIFFERENT layers on real IAM and produce
    // different refusals, which is what the read-path pair below asserts:
    // CreateUser, 65 chars   -> ValidationError (length constraint)
    // GetUser,    65 chars   -> NoSuchEntity    (the lookup misses)
    // GetUser,    '/' in name-> ValidationError (character class)
    private const string MsgBadCharset = "The specified value for userName is invalid. It must contain only alphanumeric characters and/or the following: +=,.@_-";
    private const string MsgBadPath = "The specified value for path is invalid. It must begin and end with / and contain only alphanumeric characters and/or / characters.";

    /// <summary>
    /// IAM accepts user, group, policy names and paths at their maximum length and rejects one character
    /// more, a character outside ^[\w+=,.@-]+$ or a path missing a slash with the exact ValidationError,
    /// creating nothing; GetUser rejects a bad character the same way but answers NoSuchEntity for 65
    /// characters.
    /// </summary>
    [Test]
    [DisplayName("iam.entity-name-length-and-charset-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var baseUser = FidelityContext.UniqueName("sim2real-behav-u-");
        var baseGroup = FidelityContext.UniqueName("sim2real-behav-g-");
        var basePolicy = FidelityContext.UniqueName("sim2real-behav-p-");

        // ---------- accepted: exactly at the documented maximum ----------
        var maxUser = Pad(baseUser, MaxUserName);
        Ensure(maxUser.Length == MaxUserName, $"test setup bug: padded name is {maxUser.Length} chars, want {MaxUserName}");
        var created = (await iam.CreateUserAsync(new CreateUserRequest { UserName = maxUser })).User;
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = maxUser }));
        Ensure(
            created.UserName == maxUser,
            $"a {MaxUserName}-character user name is legal and must round-trip verbatim, got {Py.Repr(created.UserName)}");
        Ensure(
            (await iam.GetUserAsync(new GetUserRequest { UserName = maxUser })).User.UserName == maxUser,
            $"GetUser must echo the {MaxUserName}-character name it was just created with");

        var maxGroup = Pad(baseGroup, MaxGroupName);
        await iam.CreateGroupAsync(new CreateGroupRequest { GroupName = maxGroup });
        ctx.OnCleanup(() => iam.DeleteGroupAsync(new DeleteGroupRequest { GroupName = maxGroup }));
        Ensure(
            (await iam.GetGroupAsync(new GetGroupRequest { GroupName = maxGroup })).Group.GroupName == maxGroup,
            $"a {MaxGroupName}-character group name is legal and must round-trip");

        var maxPolicy = Pad(basePolicy, MaxPolicyName);
        var maxPolicyArn = (await iam.CreatePolicyAsync(new CreatePolicyRequest { PolicyName = maxPolicy, PolicyDocument = AllowS3List })).Policy.Arn;
        ctx.OnCleanup(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = maxPolicyArn }));
        Ensure(
            maxPolicyArn.EndsWith("/" + maxPolicy, StringComparison.Ordinal),
            $"a {MaxPolicyName}-character policy name is legal; ARN {Py.Repr(maxPolicyArn)} must end with it");

        // A 512-character path is legal (leading and trailing '/' included in the count).
        var maxPath = "/sim2real-behav/" + (new string('p', (MaxPath - "/sim2real-behav/".Length) - 1)) + "/";
        Ensure(maxPath.Length == MaxPath, $"test setup bug: built path is {maxPath.Length} chars, want {MaxPath}");
        var pathUser = FidelityContext.UniqueName("sim2real-behav-pu-");
        var pathCreated = (await iam.CreateUserAsync(new CreateUserRequest { UserName = pathUser, Path = maxPath })).User;
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = pathUser }));
        Ensure(pathCreated.Path == maxPath, $"a {MaxPath}-character path is legal and must round-trip, got {Py.Repr(pathCreated.Path)}");

        // ---------- rejected: one character over the maximum ----------
        var overUser = Pad(baseUser, MaxUserName + 1);
        await RefusedExactly(
            () => iam.CreateUserAsync(new CreateUserRequest { UserName = overUser }),
            "ValidationError",
            $"1 validation error detected: Value at 'userName' failed to satisfy constraint: Member must have length less than or equal to {MaxUserName}",
            $"CreateUser with a {MaxUserName + 1}-character user name");

        // GetUser applies the CHARACTER-CLASS half of userNameType but NOT the length half, so:
        // * a 65-character name reaches the lookup and comes back NoSuchEntity, and
        // * a name containing '/' is refused before the lookup with ValidationError.
        // Both are asserted, because the pair is the actual contract and each direction alone is
        // satisfiable by an emulator that validates everything or nothing on reads.
        await RefusedExactly(
            () => iam.GetUserAsync(new GetUserRequest { UserName = overUser }),
            "NoSuchEntity",
            $"The user with name {overUser} cannot be found.",
            $"GetUser with a {MaxUserName + 1}-character name (length is not enforced on reads)");
        await RefusedExactly(
            () => iam.GetUserAsync(new GetUserRequest { UserName = baseUser + "/tail" }),
            "ValidationError",
            MsgBadCharset,
            "GetUser with a '/' in the name (the character class is enforced on reads)");

        var overGroup = Pad(baseGroup, MaxGroupName + 1);
        await RefusedExactly(
            () => iam.CreateGroupAsync(new CreateGroupRequest { GroupName = overGroup }),
            "ValidationError",
            $"1 validation error detected: Value at 'groupName' failed to satisfy constraint: Member must have length less than or equal to {MaxGroupName}",
            $"CreateGroup with a {MaxGroupName + 1}-character group name");

        var overPolicy = Pad(basePolicy, MaxPolicyName + 1);
        await RefusedExactly(
            () => iam.CreatePolicyAsync(new CreatePolicyRequest { PolicyName = overPolicy, PolicyDocument = AllowS3List }),
            "ValidationError",
            $"1 validation error detected: Value at 'policyName' failed to satisfy constraint: Member must have length less than or equal to {MaxPolicyName}",
            $"CreatePolicy with a {MaxPolicyName + 1}-character policy name");

        var overPath = "/sim2real-behav/" + (new string('p', MaxPath - "/sim2real-behav/".Length)) + "/";
        Ensure(overPath.Length == MaxPath + 1, $"test setup bug: built path is {overPath.Length} chars, want {MaxPath + 1}");
        await RefusedExactly(
            () => iam.CreateUserAsync(new CreateUserRequest { UserName = FidelityContext.UniqueName("sim2real-behav-op-"), Path = overPath }),
            "ValidationError",
            $"1 validation error detected: Value at 'path' failed to satisfy constraint: Member must have length less than or equal to {MaxPath}",
            $"CreateUser with a {MaxPath + 1}-character path");

        // ---------- rejected: a character outside the name character class ----------
        foreach (var badChar in BadNameChars)
        {
            var badUser = baseUser + badChar + "tail";
            await RefusedExactly(
                () => iam.CreateUserAsync(new CreateUserRequest { UserName = badUser }),
                "ValidationError",
                MsgBadCharset,
                $"CreateUser with {Py.Repr(badChar)} (outside userNameType's ^[\\w+=,.@-]+$ class)");
        }

        // ---------- rejected: a path missing its leading or trailing slash ----------
        foreach (var badPath in new[] { "sim2real-behav/", "/sim2real-behav", "sim2real-behav" })
        {
            await RefusedExactly(
                () => iam.CreateUserAsync(new CreateUserRequest { UserName = FidelityContext.UniqueName("sim2real-behav-bp-"), Path = badPath }),
                "ValidationError",
                MsgBadPath,
                $"CreateUser with Path={Py.Repr(badPath)} (pathType needs a leading AND trailing '/')");
        }

        // ---------- effect absent: none of the rejected creates left an entity behind ----------
        var allUserNames = new HashSet<string>();
        var paginator = iam;

        await foreach (var page in paginator.Paginators.ListUsers(new ListUsersRequest()).Responses)
        {
            allUserNames.UnionWith((page.Users ?? []).Select(u => u.UserName));
        }

        HashSet<string> leaked = (allUserNames.Where(n => n.StartsWith(baseUser, StringComparison.Ordinal) || n.StartsWith("sim2real-behav-bp-", StringComparison.Ordinal) || n.StartsWith("sim2real-behav-op-", StringComparison.Ordinal)).ToHashSet()).Except([
            maxUser,
        ]).ToHashSet();
        Ensure(
            leaked.SetEquals([]),
            $"rejected CreateUser calls must persist nothing; these leaked into ListUsers: {Py.Repr(leaked.Order(StringComparer.Ordinal).ToList())}");

        // ---------- control: after all the rejections, a legal create still works ----------
        var okUser = FidelityContext.UniqueName("sim2real-behav-ok-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = okUser, Path = EntityPath });
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = okUser }));
        Ensure(
            (await iam.GetUserAsync(new GetUserRequest { UserName = okUser })).User.Path == "/sim2real-behav/",
            "a legal name and path must still be accepted after the rejection legs");
    }

    /// <summary>
    /// Call fn(); return its (Code, Message). An unexpected SUCCESS raises, so a target that accepts a name
    /// real IAM refuses cannot read as a mere code mismatch.
    /// </summary>
    private static Task<(string Code, string Message)> Err<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected the call to be rejected, but it SUCCEEDED and returned {Py.Repr(result)}");

    /// <summary>
    /// fn() is refused with exactly `code` and exactly `message`.
    /// </summary>
    private static async Task RefusedExactly<T>(Func<Task<T>> fn, string code, string message, string what)
    {
        var (gotCode, gotMessage) = await Err(fn);
        Ensure(gotCode == code, $"{Py.Str(what)}: expected {code}, got {Py.Repr(gotCode)}");
        Ensure(gotMessage == message, $"{Py.Str(what)}: expected message {Py.Repr(message)}, got {Py.Repr(gotMessage)}");
    }

    /// <summary>
    /// `base` extended with `filler` to exactly target_len chars (base must be shorter).
    /// </summary>
    private static string Pad(string baseValue, int targetLen, string filler = "x")
    {
        Ensure(baseValue.Length < targetLen, $"base {Py.Repr(baseValue)} already exceeds {targetLen}");
        return baseValue + (Repeat(filler, targetLen - baseValue.Length));
    }
}
