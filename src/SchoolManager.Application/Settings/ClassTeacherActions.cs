using SchoolManager.Application.Common;
using SchoolManager.Application.Security;

namespace SchoolManager.Application.SchoolSettings;

/// <summary>A staff member who can be given a class, or who still holds one after leaving.</summary>
/// <param name="Left">Left the school. Still named where they hold a class, but not offered for a new one.</param>
public sealed record ClassStaffChoice(long Id, string Name, bool HasTeacherLogin, bool Left = false);

public sealed record SubjectChoice(long Id, string Name);

/// <summary>One teacher with a subject (or all of it) in a section, from TBL-18.</summary>
public sealed record SectionTeacherRow(long Id, long StaffId, string Name, long? SubjectId, string? Subject);

/// <summary>Who teaches a section of the current school year.</summary>
/// <param name="ClassTeacherId">TBL-15 class_teacher_id. Null if nobody has been chosen yet.</param>
/// <param name="Version">The section's row version as read, for "Someone else changed this".</param>
/// <param name="Subjects">The subjects of this class, to choose from for a subject teacher.</param>
public sealed record SectionTeachers(
    long SectionId,
    string Name,
    long? ClassTeacherId,
    long Version,
    IReadOnlyList<SectionTeacherRow> Teachers,
    IReadOnlyList<SubjectChoice> Subjects);

public sealed record TeacherSetup(IReadOnlyList<ClassStaffChoice> Staff, IReadOnlyList<SectionTeachers> Sections);

/// <summary>Class teachers and subject teachers (TASK-053). Each change is one transaction with a history row.</summary>
public interface IClassTeacherStore
{
    Result<TeacherSetup> ReadTeachers();

    /// <param name="staffId">Null takes the class teacher off the section.</param>
    Result SetClassTeacher(long sectionId, long version, long? staffId, CurrentUser user);

    /// <param name="subjectId">Null if the teacher takes the whole section, for example a class teacher.</param>
    Result AddSectionTeacher(long sectionId, long staffId, long? subjectId, CurrentUser user);

    Result RemoveSectionTeacher(long id, CurrentUser user);
}

/// <summary>The principal's page of class teachers. It is part of Classes in UI-42, so the settings permission applies.</summary>
public sealed class ReadTeacherSetupAction(IClassTeacherStore store) : IAction
{
    public static Permission Permission => ReadClassesAction.Permission;

    public async Task<Result<TeacherSetup>> RunAsync(CurrentUser user)
    {
        var allowed = ClassSettingsAccess.Check(user, Permission);

        return allowed.IsSuccess
            ? await Task.Run(store.ReadTeachers)
            : Result.Failure<TeacherSetup>(allowed.Error!);
    }
}

public sealed class SetClassTeacherAction(IClassTeacherStore store) : IAction
{
    public static Permission Permission => SaveClassesAction.Permission;

    public async Task<Result> RunAsync(CurrentUser user, long sectionId, long version, long? staffId)
    {
        var allowed = ClassSettingsAccess.Check(user, Permission);

        return allowed.IsSuccess
            ? await Task.Run(() => store.SetClassTeacher(sectionId, version, staffId, user))
            : allowed;
    }
}

public sealed class AddSectionTeacherAction(IClassTeacherStore store) : IAction
{
    public static Permission Permission => SaveClassesAction.Permission;

    public async Task<Result> RunAsync(CurrentUser user, long sectionId, long staffId, long? subjectId)
    {
        var allowed = ClassSettingsAccess.Check(user, Permission);

        return allowed.IsSuccess
            ? await Task.Run(() => store.AddSectionTeacher(sectionId, staffId, subjectId, user))
            : allowed;
    }
}

public sealed class RemoveSectionTeacherAction(IClassTeacherStore store) : IAction
{
    public static Permission Permission => SaveClassesAction.Permission;

    public async Task<Result> RunAsync(CurrentUser user, long id)
    {
        var allowed = ClassSettingsAccess.Check(user, Permission);

        return allowed.IsSuccess ? await Task.Run(() => store.RemoveSectionTeacher(id, user)) : allowed;
    }
}
