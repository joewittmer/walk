namespace Walk.Core;

public interface IFileSplitter
{
    bool CanSplit(string path);

    IReadOnlyList<ReviewUnit> Split(string path, string content);
}
