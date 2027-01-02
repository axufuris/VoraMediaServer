using Vora.Application.Analysis;
using Vora.Application.Libraries.ViewModels;
using Vora.Application.Media;
using Vora.Application.VideoPeople;
using Vora.Application.VideoPeople.Requests;
using Vora.Domain.Entities.Media;

namespace Vora.Application.Tests.VideoPeople;

public class VideoPeopleManagerTests
{
    private static readonly MediaAccessFilter Access = new() { HasAllLibraryAccess = true };
    private readonly IVideoPeopleRepository _repository = Substitute.For<IVideoPeopleRepository>();
    private readonly IVideoPersonPhotoStore _photos = Substitute.For<IVideoPersonPhotoStore>();
    private readonly IClientNotifier _notifier = Substitute.For<IClientNotifier>();
    private readonly VideoPerson _person = new() { Name = "Ada Salt", NameKey = "ada salt", PhotoUrl = "/api/artwork/custom/person_old.jpg" };

    private static CancellationToken Stop => TestContext.Current.CancellationToken;

    private VideoPeopleManager Manager()
    {
        _repository.FindAsync(_person.Id, Arg.Any<CancellationToken>()).Returns(_person);
        _repository.AddAsync(Arg.Any<VideoPerson>(), Arg.Any<CancellationToken>()).Returns(true);
        _repository.SaveAsync(Arg.Any<CancellationToken>()).Returns(true);
        return new VideoPeopleManager(_repository, _photos, _notifier);
    }

    [Fact]
    public async Task A_new_name_is_tidied_and_told_to_every_client()
    {
        var result = await Manager().CreateAsync(new CreateVideoPersonRequest { Name = "  Ben   Reed " }, Stop);

        result.Outcome.Should().Be(VideoPersonOutcome.Saved);
        result.Person?.Name.Should().Be("Ben Reed");
        await _repository.Received(1).AddAsync(Arg.Is<VideoPerson>(p => p.NameKey == "ben reed"), Arg.Any<CancellationToken>());
        await _notifier.Received(1).NotifyVideoPeopleChangedAsync();
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task A_person_needs_a_name(string name) =>
        await Manager().Invoking(m => m.CreateAsync(new CreateVideoPersonRequest { Name = name }, Stop)).Should().ThrowAsync<InvalidOperationException>();

    [Fact]
    public async Task A_name_somebody_else_has_is_refused_and_their_own_is_not()
    {
        var manager = Manager();
        _repository.FindIdByNameAsync("Ada Salt", Arg.Any<CancellationToken>()).Returns(_person.Id);
        _repository.FindIdByNameAsync("Ben", Arg.Any<CancellationToken>()).Returns(Guid.NewGuid());

        (await manager.CreateAsync(new CreateVideoPersonRequest { Name = "Ada Salt" }, Stop)).Outcome.Should().Be(VideoPersonOutcome.NameTaken);
        (await manager.UpdateAsync(_person.Id, new UpdateVideoPersonRequest { Name = "Ben" }, Stop)).Outcome.Should().Be(VideoPersonOutcome.NameTaken);
        (await manager.UpdateAsync(_person.Id, new UpdateVideoPersonRequest { Name = "Ada Salt", Note = " " }, Stop)).Outcome.Should().Be(VideoPersonOutcome.Saved);
        _person.Note.Should().BeNull();
    }

    [Fact]
    public async Task A_person_with_nothing_to_watch_is_shown_to_admins_only()
    {
        var manager = Manager();
        _repository.GetVideosAsync(_person.Id, null, Access, Arg.Any<CancellationToken>()).Returns(new List<LibraryItemVM>());

        (await manager.GetAsync(_person.Id, null, Access, isAdmin: false, Stop)).Should().BeNull();
        (await manager.GetAsync(_person.Id, null, Access, isAdmin: true, Stop)).Should().NotBeNull();
    }

    [Fact]
    public async Task A_new_photo_takes_the_old_one_away()
    {
        _photos.GrabFrameAsync(Arg.Any<VideoFrameSource>(), 12, Arg.Any<CancellationToken>()).Returns([1]);
        _photos.SaveAsync(_person.Id, Arg.Any<byte[]>(), null, Arg.Any<CancellationToken>()).Returns("/api/artwork/custom/person_new.jpg");
        var video = Guid.NewGuid();
        _repository.GetFrameSourceAsync(video, Arg.Any<CancellationToken>()).Returns(new VideoFrameSource("a.mkv", null));

        var url = await Manager().UseFrameAsync(_person.Id, new VideoPersonFrameRequest { MediaItemId = video, Seconds = 12 }, Stop);

        url.Should().Be(_person.PhotoUrl).And.EndWith("person_new.jpg");
        _photos.Received(1).Remove("/api/artwork/custom/person_old.jpg");
    }

    [Fact]
    public async Task Merging_removes_only_the_photo_that_is_left_over()
    {
        var duplicate = new VideoPerson { Name = "Ada S", PhotoUrl = "/api/artwork/custom/person_other.jpg" };
        _repository.FindAsync(duplicate.Id, Arg.Any<CancellationToken>()).Returns(duplicate);
        var manager = Manager();

        (await manager.MergeAsync(_person.Id, duplicate.Id, Stop)).Should().BeTrue();
        _photos.Received(1).Remove(duplicate.PhotoUrl);

        _person.PhotoUrl = null;
        await manager.MergeAsync(_person.Id, duplicate.Id, Stop);
        _photos.Received(1).Remove(duplicate.PhotoUrl);
        await manager.Invoking(m => m.MergeAsync(_person.Id, _person.Id, Stop)).Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task Somebody_both_added_and_removed_stays()
    {
        var (video, person) = (Guid.NewGuid(), Guid.NewGuid());
        _repository.ChangeTagsAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>()).Returns(true);

        await Manager().TagAsync(new TagVideoPeopleRequest { MediaItemIds = [video, video], AddPersonIds = [person], RemovePersonIds = [person] }, Stop);

        await _repository.Received(1).ChangeTagsAsync(
            Arg.Is<IReadOnlyCollection<Guid>>(v => v.Count == 1),
            Arg.Is<IReadOnlyCollection<Guid>>(a => a.Single() == person),
            Arg.Is<IReadOnlyCollection<Guid>>(r => r.Count == 0),
            Arg.Any<CancellationToken>());
    }
}
