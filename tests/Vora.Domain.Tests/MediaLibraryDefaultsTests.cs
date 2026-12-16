using Vora.Domain.Entities.Library;
using Vora.Domain.Enums;

namespace Vora.Domain.Tests;

public class MediaLibraryDefaultsTests
{
    [Fact]
    public void A_library_row_or_backup_without_a_marker_source_keeps_detecting_on_this_server()
    {
        new MediaLibrary { Name = "Movies" }.MarkerSource.Should().Be(MarkerSource.ServerDetection);
    }
}
