// After Disruptor.Surface (D:\Disruptor\CodeGen, Model/LocationInfo.cs, MIT).
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace Rdpg.SourceGenerator.Model;

// A source location as values, so a cached stage never holds a Location
// (RDPG-SOURCEGEN-006(2)). A real Location is made again when the diagnostic
// is reported.
#pragma implements RDPG-SOURCEGEN-006(2)
internal sealed record LocationInfo(string FilePath, TextSpan Span, LinePositionSpan LineSpan)
{
    public static LocationInfo? From(Location? location) =>
        location is { SourceTree: not null } ? new LocationInfo(location.SourceTree.FilePath, location.SourceSpan, location.GetLineSpan().Span) : null;

    public Location ToLocation() => Location.Create(FilePath, Span, LineSpan);
}
