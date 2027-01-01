using Vora.Application.Libraries.ViewModels;
using Vora.Domain.Entities.Library;
using Vora.Domain.Enums;

namespace Vora.Application.Tests.Libraries;

public class LibraryTypeNameTests
{
    public static TheoryData<LibraryType> CreatableTypes => new(Enum.GetValues<LibraryType>().Where(t => t.CanBeCreated()));

    [Theory]
    [MemberData(nameof(CreatableTypes))]
    public void Every_type_a_library_can_have_is_sent_by_its_name(LibraryType type)
    {
        var library = new MediaLibrary { Name = "Shelf", Type = type };

        MediaLibraryVM.Projection.Compile()(library).Type.Should().Be(type.ToString());
        LibrarySummaryVM.Projection.Compile()(library).Type.Should().Be(type.ToString());
    }
}
