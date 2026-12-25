namespace SchoolManager.Application.Students;

/// <summary>
/// Students with the same parent phone, who may be brothers and sisters (DEC-75). It may also be the phone
/// of a hostel or a neighbour, so staff decide.
/// </summary>
/// <param name="Phone">Names the group. If more phones give the same students, this is one of them.</param>
/// <param name="InFile">At least one.</param>
/// <param name="InSchool">With the brothers and sisters they are already linked to.</param>
public sealed record PhoneGroup(string Phone, IReadOnlyList<ImportStudent> InFile, IReadOnlyList<KnownStudent> InSchool)
{
    /// <summary>A larger group may have one made-up phone for everybody, so Tick all leaves it out (DEC-78).</summary>
    public const int MostForTickAll = 6;

    public int Count => InFile.Count + InSchool.Count;

    public bool IsLarge => Count > MostForTickAll;

    internal string Key => $"{string.Join(' ', InFile.Select(one => one.Row))}|{string.Join(' ', InSchool.Select(one => one.Id))}";
}

/// <summary>Students to link: rows of the file, and students who are in the school already.</summary>
public sealed record ImportFamily(IReadOnlyList<int> Rows, IReadOnlyList<long> StudentIds);

/// <param name="Families">No student is in two of them.</param>
public sealed record ImportPlan(IReadOnlyList<ImportStudent> Students, IReadOnlyList<ImportFamily> Families);

public sealed partial class ImportCheck
{
    /// <summary>The groups among the students who would be imported, those with the most students last.</summary>
    public IReadOnlyList<PhoneGroup> Groups(bool withPossible)
    {
        var known = _facts.Students.Where(one => one.IsActive).ToList();
        var byPhone = known.SelectMany(one => one.Phones.Select(phone => (phone, one))).ToLookup(pair => pair.phone, pair => pair.one);
        var families = known.Where(one => one.FamilyId is not null).ToLookup(one => one.FamilyId!.Value);

        return Chosen(withPossible)
            .SelectMany(one => one.Admission.Parents.Select(parent => parent.Phone).OfType<string>().Distinct().Select(phone => (phone, one)))
            .GroupBy(pair => pair.phone, pair => pair.one)
            .Select(group => new PhoneGroup(
                group.Key,
                group.ToList(),
                byPhone[group.Key].SelectMany(one => one.FamilyId is { } family ? families[family] : [one])
                    .DistinctBy(one => one.Id).OrderBy(one => one.Id).ToList()))
            .Where(group => group.Count > 1)
            .DistinctBy(group => group.Key)
            .OrderBy(group => group.Count).ThenBy(group => group.InFile[0].Row)
            .ToList();
    }

    /// <summary>What is saved if these groups, named by their phones, are linked.</summary>
    /// <returns>Null if one of the groups is not there.</returns>
    public ImportPlan? Plan(bool withPossible, IReadOnlyCollection<string> linked)
    {
        ArgumentNullException.ThrowIfNull(linked);
        var chosen = linked.Count == 0 ? [] : Groups(withPossible).Where(group => linked.Contains(group.Phone)).ToList();

        if (chosen.Count != linked.Count)
        {
            return null;
        }

        // A student can be in two groups, with the father's and with the mother's phone. Then all of them are one family.
        var families = new List<(HashSet<int> Rows, HashSet<long> Ids)>();
        var ofRow = new Dictionary<int, (HashSet<int> Rows, HashSet<long> Ids)>();
        var ofStudent = new Dictionary<long, (HashSet<int> Rows, HashSet<long> Ids)>();

        foreach (var group in chosen)
        {
            var one = (Rows: group.InFile.Select(student => student.Row).ToHashSet(), Ids: group.InSchool.Select(student => student.Id).ToHashSet());
            var touching = one.Rows.Where(ofRow.ContainsKey).Select(row => ofRow[row])
                .Concat(one.Ids.Where(ofStudent.ContainsKey).Select(id => ofStudent[id]))
                .DistinctBy(other => other.Rows, ReferenceEqualityComparer.Instance).ToList();

            foreach (var other in touching)
            {
                one.Rows.UnionWith(other.Rows);
                one.Ids.UnionWith(other.Ids);
                families.RemoveAll(family => ReferenceEquals(family.Rows, other.Rows));
            }

            families.Add(one);

            foreach (var row in one.Rows)
            {
                ofRow[row] = one;
            }

            foreach (var id in one.Ids)
            {
                ofStudent[id] = one;
            }
        }

        return new ImportPlan(
            Chosen(withPossible), families.Select(one => new ImportFamily([.. one.Rows.Order()], [.. one.Ids.Order()])).ToList());
    }

    /// <summary>True if these groups have the same students in both checks.</summary>
    internal bool HasSameGroups(ImportCheck other, bool withPossible, IReadOnlyCollection<string> linked)
    {
        if (linked.Count == 0)
        {
            return true;
        }

        return Keys(this).SequenceEqual(Keys(other));

        IEnumerable<string> Keys(ImportCheck check) => check.Groups(withPossible)
            .Where(group => linked.Contains(group.Phone)).OrderBy(group => group.Phone, StringComparer.Ordinal)
            .Select(group => $"{group.Phone}|{group.Key}");
    }
}
