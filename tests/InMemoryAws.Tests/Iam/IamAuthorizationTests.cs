using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken;
using Amazon.SecurityToken.Model;
using Shouldly;
using Tag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.Iam;

/// <summary>
/// What a caller may do in IAM and STS: everything as the root user, and what its policies allow with
/// credentials the cloud issued.
/// </summary>
public sealed class IamAuthorizationTests : IDisposable
{
    private readonly InMemoryAwsCloud _cloud = new();
    private readonly AmazonIdentityManagementServiceClient _root;

    public IamAuthorizationTests() => _root = _cloud.CreateIamClient();

    public void Dispose() => _root.Dispose();

    [Test]
    public async Task AUserMayDoNothingUntilAPolicyAllowsIt()
    {
        using var alice = await ClientForUserAsync("alice");

        var refused = await Should.ThrowAsync<AmazonIdentityManagementServiceException>(() => alice.ListUsersAsync());
        await AllowAsync("alice", "iam:ListUsers");

        refused.ErrorCode.ShouldBe("AccessDenied");
        refused.StatusCode.ShouldBe(System.Net.HttpStatusCode.Forbidden);
        refused.Message.ShouldStartWith(
            "User: arn:aws:iam::000000000000:user/alice is not authorized to perform: iam:ListUsers on resource: arn:aws:iam::000000000000:user/ " +
            "because no identity-based policy allows the iam:ListUsers action");
        (await alice.ListUsersAsync()).Users.ShouldHaveSingleItem();
    }

    [Test]
    public async Task ADenyWinsOverAnAllow()
    {
        using var alice = await ClientForUserAsync("alice");
        await AllowAsync("alice", "iam:*");
        await PutAsync("alice", "deny", Policy("Deny", "iam:DeleteUser", "arn:aws:iam::*:user/alice"));
        await _root.CreateUserAsync(new CreateUserRequest("bob"));

        await alice.DeleteUserAsync(new DeleteUserRequest("bob"));

        (await Should.ThrowAsync<AmazonIdentityManagementServiceException>(() => alice.DeleteUserAsync(new DeleteUserRequest("alice"))))
            .Message.ShouldContain("with an explicit deny in an identity-based policy");
    }

    [Test]
    public async Task AUserGetsWhatItsGroupsAreAllowed()
    {
        using var alice = await ClientForUserAsync("alice");
        await _root.CreateGroupAsync(new CreateGroupRequest("auditors"));
        await _root.AttachGroupPolicyAsync(new AttachGroupPolicyRequest { GroupName = "auditors", PolicyArn = "arn:aws:iam::aws:policy/IAMReadOnlyAccess" });

        await _root.AddUserToGroupAsync(new AddUserToGroupRequest("auditors", "alice"));

        (await alice.ListGroupsAsync()).Groups.ShouldHaveSingleItem();
        await Should.ThrowAsync<AmazonIdentityManagementServiceException>(() => alice.CreateGroupAsync(new CreateGroupRequest("more")));
    }

    [Test]
    public async Task APermissionsBoundaryCapsWhatPoliciesAllow()
    {
        using var alice = await ClientForUserAsync("alice");
        await AllowAsync("alice", "iam:*");
        var boundary = (await _root.CreatePolicyAsync(new CreatePolicyRequest { PolicyName = "cap", PolicyDocument = Policy("Allow", "iam:List*") })).Policy.Arn;

        await _root.PutUserPermissionsBoundaryAsync(new PutUserPermissionsBoundaryRequest { UserName = "alice", PermissionsBoundary = boundary });

        (await alice.ListUsersAsync()).Users.ShouldHaveSingleItem();
        (await Should.ThrowAsync<AmazonIdentityManagementServiceException>(() => alice.CreateUserAsync(new CreateUserRequest("bob"))))
            .Message.ShouldContain("because no permissions boundary allows the iam:CreateUser action");
    }

    [Test]
    public async Task AConditionIsEvaluatedAgainstTheRequest()
    {
        using var alice = await ClientForUserAsync("alice");
        await PutAsync("alice", "tagged", """
            {"Version":"2012-10-17","Statement":[{"Effect":"Allow","Action":["iam:CreateUser","iam:TagUser"],"Resource":"*",
            "Condition":{"StringEquals":{"aws:RequestTag/team":"${aws:username}"}}}]}
            """);

        await alice.CreateUserAsync(new CreateUserRequest { UserName = "helper", Tags = [new Tag { Key = "team", Value = "alice" }] });

        await Should.ThrowAsync<AmazonIdentityManagementServiceException>(() => alice.CreateUserAsync(new CreateUserRequest("untagged")));
    }

    [Test]
    public async Task AnAccessKeyWorksOnlyWhileItIsActiveAndItsSecretIsRight()
    {
        await _root.CreateUserAsync(new CreateUserRequest("alice"));
        var key = (await _root.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = "alice" })).AccessKey;
        using var sts = _cloud.CreateStsClient(new BasicAWSCredentials(key.AccessKeyId, key.SecretAccessKey));
        using var forged = _cloud.CreateStsClient(new BasicAWSCredentials(key.AccessKeyId, "not-the-secret"));

        var identity = await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest());
        var wrongSecret = await Should.ThrowAsync<AmazonSecurityTokenServiceException>(() => forged.GetCallerIdentityAsync(new GetCallerIdentityRequest()));
        await _root.UpdateAccessKeyAsync(new UpdateAccessKeyRequest { UserName = "alice", AccessKeyId = key.AccessKeyId, Status = StatusType.Inactive });
        var inactive = await Should.ThrowAsync<AmazonSecurityTokenServiceException>(() => sts.GetCallerIdentityAsync(new GetCallerIdentityRequest()));

        identity.Arn.ShouldBe("arn:aws:iam::000000000000:user/alice");
        wrongSecret.ErrorCode.ShouldBe("SignatureDoesNotMatch");
        inactive.ErrorCode.ShouldBe("InvalidClientTokenId");
    }

    [Test]
    public async Task CredentialsTheCloudDidNotIssueAreTheRootUser()
    {
        using var iam = _cloud.CreateIamClient(new BasicAWSCredentials("test", "test"));
        using var sts = _cloud.CreateStsClient(new BasicAWSCredentials("test", "test"));

        await iam.CreateUserAsync(new CreateUserRequest("alice"));

        (await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Arn.ShouldBe("arn:aws:iam::000000000000:root");
    }

    private async Task<AmazonIdentityManagementServiceClient> ClientForUserAsync(string name)
    {
        await _root.CreateUserAsync(new CreateUserRequest(name));
        var key = (await _root.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = name })).AccessKey;
        return _cloud.CreateIamClient(new BasicAWSCredentials(key.AccessKeyId, key.SecretAccessKey));
    }

    private Task<PutUserPolicyResponse> AllowAsync(string user, string action) => PutAsync(user, "allow", Policy("Allow", action));

    private Task<PutUserPolicyResponse> PutAsync(string user, string name, string document) =>
        _root.PutUserPolicyAsync(new PutUserPolicyRequest { UserName = user, PolicyName = name, PolicyDocument = document });

    private static string Policy(string effect, string action, string resource = "*") =>
        $$"""{"Version":"2012-10-17","Statement":[{"Effect":"{{effect}}","Action":"{{action}}","Resource":"{{resource}}"}]}""";
}
