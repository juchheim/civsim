using System;
using System.Collections.Generic;
using System.Linq;
using CivSim.Content;

namespace CivSim.Tests;

public class E8PromotionValidationTests
{
    [Fact]
    public void Complete_draft_E8_is_valid()
    {
        Report report = Validate(ContentFixture.Files());

        Assert.DoesNotContain(report.Issues, issue => issue.Code == "V25" && issue.Severity == Severity.Error);
    }

    [Fact]
    public void Complete_numeric_E8_is_valid()
    {
        var files = ContentFixture.Files();
        SetE8Statuses(files, "numeric");
        Report report = Validate(files);

        Assert.False(report.Issues.Any(issue => issue.Code == "V25" && issue.Severity == Severity.Error),
            ContentFixture.Describe(report));
    }

    [Fact]
    public void Mixed_E8_promotion_is_rejected()
    {
        var files = ContentFixture.Files();
        SetProjectStatus(files, "AGR-14", "numeric");
        Report report = Validate(files);

        Assert.Contains(report.Issues, issue => issue.Code == "V25" && issue.Severity == Severity.Error &&
            issue.Message.Contains("all 66 projects", StringComparison.Ordinal));
    }

    [Fact]
    public void Missing_E8_node_is_rejected_as_incomplete_scope()
    {
        var files = ContentFixture.Files();
        RemoveProject(files, "AGR-14");
        Report report = Validate(files);

        Assert.Contains(report.Issues, issue => issue.Code == "V25" && issue.Severity == Severity.Error &&
            issue.Message.Contains("expected 66", StringComparison.Ordinal));
    }

    private static Report Validate(List<(string Path, string Text)> files)
    {
        (ContentSet set, Report report) = ContentFixture.Load(files);
        return Validator.Run(set, report);
    }

    private static void SetE8Statuses(List<(string Path, string Text)> files, string status)
    {
        (ContentSet set, _) = ContentFixture.Load(files);
        foreach (IGrouping<string, Project> group in set.Projects.Where(project => project.Era == 8).GroupBy(project => project.File))
        {
            int fileIndex = files.FindIndex(file => file.Path == group.Key);
            string text = files[fileIndex].Text;
            foreach (Project project in group.OrderByDescending(project => text.IndexOf($"  - id: {project.Id}\n", StringComparison.Ordinal)))
                text = ChangeProjectStatus(text, project.Id, status);
            files[fileIndex] = (group.Key, text);
        }
    }

    private static void SetProjectStatus(List<(string Path, string Text)> files, string id, string status)
    {
        (ContentSet set, _) = ContentFixture.Load(files);
        Project project = set.ById[id];
        int fileIndex = files.FindIndex(file => file.Path == project.File);
        files[fileIndex] = (project.File, ChangeProjectStatus(files[fileIndex].Text, id, status));
    }

    private static string ChangeProjectStatus(string text, string id, string status)
    {
        string marker = $"  - id: {id}\n";
        int start = text.IndexOf(marker, StringComparison.Ordinal);
        if (start < 0) throw new InvalidOperationException($"Could not find project {id}.");
        int next = text.IndexOf("\n  - id: ", start + marker.Length, StringComparison.Ordinal);
        if (next < 0) next = text.Length;
        string block = text[start..next];
        const string oldStatus = "    status: draft";
        int statusAt = block.IndexOf(oldStatus, StringComparison.Ordinal);
        if (statusAt < 0) throw new InvalidOperationException($"Could not find draft status for {id}.");
        block = block[..statusAt] + $"    status: {status}" + block[(statusAt + oldStatus.Length)..];
        return text[..start] + block + text[next..];
    }

    private static void RemoveProject(List<(string Path, string Text)> files, string id)
    {
        (ContentSet set, _) = ContentFixture.Load(files);
        Project project = set.ById[id];
        int fileIndex = files.FindIndex(file => file.Path == project.File);
        string text = files[fileIndex].Text;
        string marker = $"  - id: {id}\n";
        int start = text.IndexOf(marker, StringComparison.Ordinal);
        int next = text.IndexOf("\n  - id: ", start + marker.Length, StringComparison.Ordinal);
        if (next < 0) next = text.Length;
        else next++;
        files[fileIndex] = (project.File, text.Remove(start, next - start));
    }
}
