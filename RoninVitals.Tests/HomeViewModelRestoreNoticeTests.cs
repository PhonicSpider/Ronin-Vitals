using RoninVitals.ViewModels;
using Xunit;

namespace RoninVitals.Tests;

public class HomeViewModelRestoreNoticeTests
{
    private static HomeViewModel Create(Func<Task<string?>>? describe) => new(_ => { }, () => { }, describeRecentRestorePoint: describe);

    [Fact]
    public async Task ShowsTheEarlierPointNoticeOnceItIsWorkedOut()
    {
        var ready = new TaskCompletionSource();
        var workedOut = new TaskCompletionSource<string?>();
        var viewModel = Create(() => workedOut.Task);
        viewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(HomeViewModel.HasEarlierRestorePointNotice)) ready.TrySetResult();
        };

        workedOut.SetResult("Windows' last restore point was made about 2 hours ago.");
        await ready.Task.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.True(viewModel.HasEarlierRestorePointNotice);
        Assert.Contains("2 hours ago", viewModel.EarlierRestorePointNotice);
    }

    [Fact]
    public void ShowsNothingWhenNoNoticeIsSupplied() =>
        Assert.False(Create(describe: null).HasEarlierRestorePointNotice);
}
