using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Shouldly;

// The SDK's analyzer refuses every path but "/", as it reads the pattern's ^(a)|(b)$ as either end alone.
#pragma warning disable IdentityManagementService1002

namespace InMemoryAws.Tests.Iam;

/// <summary>IAM through the AWS SDK's client, as the account's root user: what it keeps, and how it refuses.</summary>
public sealed class IamClientTests : IDisposable
{
    private const string AllowAll = """{"Version":"2012-10-17","Statement":[{"Effect":"Allow","Action":"*","Resource":"*"}]}""";
    private const string TrustAccount =
        """{"Version":"2012-10-17","Statement":[{"Effect":"Allow","Principal":{"AWS":"arn:aws:iam::000000000000:root"},"Action":"sts:AssumeRole"}]}""";

    private readonly InMemoryAwsCloud _cloud = new() { IamEnforcement = IamEnforcement.Strict };
    private readonly AmazonIdentityManagementServiceClient _iam;

    public IamClientTests() => _iam = _cloud.CreateIamClient();

    public void Dispose() => _iam.Dispose();

    [Test]
    public async Task AUserIsKeptWithItsPathAndTags()
    {
        var created = (await _iam.CreateUserAsync(new CreateUserRequest
        {
            UserName = "alice",
            Path = "/staff/",
            Tags = [new Tag { Key = "team", Value = "orders" }],
        })).User;

        var user = (await _iam.GetUserAsync(new GetUserRequest { UserName = "alice" })).User;

        user.Arn.ShouldBe("arn:aws:iam::000000000000:user/staff/alice");
        user.UserId.ShouldBe(created.UserId);
        user.UserId.ShouldStartWith("AIDA");
        user.Tags.ShouldHaveSingleItem().Value.ShouldBe("orders");
        (await _iam.ListUsersAsync(new ListUsersRequest { PathPrefix = "/staff/" })).Users.ShouldHaveSingleItem().UserName.ShouldBe("alice");
    }

    [Test]
    public async Task IamIsTheSameInEveryRegion()
    {
        using var ireland = _cloud.CreateIamClient("eu-west-1");

        await ireland.CreateUserAsync(new CreateUserRequest("alice"));

        (await _iam.ListUsersAsync()).Users.ShouldHaveSingleItem().UserName.ShouldBe("alice");
    }

    [Test]
    public async Task ErrorsBecomeTheSdksExceptions()
    {
        await _iam.CreateUserAsync(new CreateUserRequest("alice"));
        await _iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = "alice" });

        (await Should.ThrowAsync<EntityAlreadyExistsException>(() => _iam.CreateUserAsync(new CreateUserRequest("ALICE"))))
            .Message.ShouldBe("User with name ALICE already exists.");
        (await Should.ThrowAsync<NoSuchEntityException>(() => _iam.GetRoleAsync(new GetRoleRequest { RoleName = "missing" })))
            .Message.ShouldBe("The role with name missing cannot be found.");
        (await Should.ThrowAsync<DeleteConflictException>(() => _iam.DeleteUserAsync(new DeleteUserRequest("alice"))))
            .Message.ShouldBe("Cannot delete entity, must delete access keys first.");
        await Should.ThrowAsync<MalformedPolicyDocumentException>(
            () => _iam.CreatePolicyAsync(new CreatePolicyRequest { PolicyName = "broken", PolicyDocument = "{}" }));
        (await Should.ThrowAsync<AmazonIdentityManagementServiceException>(() => _iam.CreateUserAsync(new CreateUserRequest("a b"))))
            .ErrorCode.ShouldBe("ValidationError");
    }

    [Test]
    public async Task AnOperationTheCloudDoesNotEmulateSaysSo()
    {
        var refused = await Should.ThrowAsync<AmazonIdentityManagementServiceException>(() => _iam.GetCredentialReportAsync());

        refused.ErrorCode.ShouldBe("NotImplemented");
    }

    [Test]
    public async Task AListingPages()
    {
        foreach (var name in new[] { "a", "b", "c" })
        {
            await _iam.CreateGroupAsync(new CreateGroupRequest(name));
        }

        var first = await _iam.ListGroupsAsync(new ListGroupsRequest { MaxItems = 2 });
        var second = await _iam.ListGroupsAsync(new ListGroupsRequest { MaxItems = 2, Marker = first.Marker });

        first.IsTruncated.ShouldBe(true);
        first.Groups.ConvertAll(group => group.GroupName).ShouldBe(["a", "b"]);
        second.IsTruncated.ShouldBe(false);
        second.Groups.ShouldHaveSingleItem().GroupName.ShouldBe("c");
    }

    [Test]
    public async Task APolicyKeepsItsVersionsAndWhatItIsAttachedTo()
    {
        var arn = (await _iam.CreatePolicyAsync(new CreatePolicyRequest { PolicyName = "everything", PolicyDocument = AllowAll })).Policy.Arn;
        await _iam.CreatePolicyVersionAsync(new CreatePolicyVersionRequest { PolicyArn = arn, PolicyDocument = AllowAll.Replace("Allow", "Deny", StringComparison.Ordinal), SetAsDefault = true });
        await _iam.CreateRoleAsync(new CreateRoleRequest { RoleName = "worker", AssumeRolePolicyDocument = TrustAccount });
        await _iam.AttachRolePolicyAsync(new AttachRolePolicyRequest { RoleName = "worker", PolicyArn = arn });

        var policy = (await _iam.GetPolicyAsync(new GetPolicyRequest { PolicyArn = arn })).Policy;
        var version = (await _iam.GetPolicyVersionAsync(new GetPolicyVersionRequest { PolicyArn = arn, VersionId = policy.DefaultVersionId })).PolicyVersion;

        policy.DefaultVersionId.ShouldBe("v2");
        policy.AttachmentCount.ShouldBe(1);
        Uri.UnescapeDataString(version.Document).ShouldContain("Deny");
        (await _iam.ListAttachedRolePoliciesAsync(new ListAttachedRolePoliciesRequest { RoleName = "worker" }))
            .AttachedPolicies.ShouldHaveSingleItem().PolicyName.ShouldBe("everything");
        await Should.ThrowAsync<DeleteConflictException>(() => _iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = arn }));
    }

    [Test]
    public async Task AwsManagedPoliciesAreThereToAttach()
    {
        const string arn = "arn:aws:iam::aws:policy/AdministratorAccess";
        await _iam.CreateUserAsync(new CreateUserRequest("alice"));

        await _iam.AttachUserPolicyAsync(new AttachUserPolicyRequest { UserName = "alice", PolicyArn = arn });

        (await _iam.GetPolicyVersionAsync(new GetPolicyVersionRequest { PolicyArn = arn, VersionId = "v1" }))
            .PolicyVersion.Document.ShouldContain("%22Effect%22%3A%20%22Allow%22");
        await Should.ThrowAsync<NoSuchEntityException>(
            () => _iam.AttachUserPolicyAsync(new AttachUserPolicyRequest { UserName = "alice", PolicyArn = "arn:aws:iam::aws:policy/NoSuchPolicy" }));
    }

    [Test]
    public async Task AnInstanceProfileHoldsARole()
    {
        await _iam.CreateRoleAsync(new CreateRoleRequest { RoleName = "worker", AssumeRolePolicyDocument = TrustAccount });
        await _iam.CreateInstanceProfileAsync(new CreateInstanceProfileRequest { InstanceProfileName = "workers" });

        await _iam.AddRoleToInstanceProfileAsync(new AddRoleToInstanceProfileRequest { InstanceProfileName = "workers", RoleName = "worker" });

        (await _iam.GetInstanceProfileAsync(new GetInstanceProfileRequest { InstanceProfileName = "workers" }))
            .InstanceProfile.Roles.ShouldHaveSingleItem().RoleName.ShouldBe("worker");
        await Should.ThrowAsync<DeleteConflictException>(() => _iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = "worker" }));
    }
}
