using SchoolManager.Application.Students;

namespace SchoolManager.Desktop.Common;

/// <summary>The lines of the lists for a class and a section of it.</summary>
internal static class ClassPicks
{
    public static IReadOnlyList<Pick<long?>> Classes(IReadOnlyList<SectionChoice> sections) =>
    [
        new(null, "All classes"),
        .. sections.DistinctBy(section => section.ClassId).Select(section => new Pick<long?>(section.ClassId, section.ClassName)),
    ];

    // Two streams of one class can both have a section A, so the stream is part of the name.
    public static IReadOnlyList<Pick<long?>> Sections(IReadOnlyList<SectionChoice> sections, long? classId) =>
    [
        new(null, "All sections"),
        .. sections.Where(section => classId is not null && section.ClassId == classId).Select(section => new Pick<long?>(
            section.Id,
            section.StreamId is null ? section.Name : $"{section.GroupName[section.ClassName.Length..].Trim()} {section.Name}")),
    ];
}
