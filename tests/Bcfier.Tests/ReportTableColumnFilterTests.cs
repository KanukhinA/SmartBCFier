using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Threading;
using System.Windows.Threading;
using Bcfier.Bcf.Bcf2;
using Bcfier.ReportTable;
using Xunit;

namespace Bcfier.Tests
{
  public class ReportTableColumnFilterTests
  {
    private static ReportTableRow MakeRow(int number, string title, string status)
    {
      var topic = new Topic
      {
        Guid = Guid.NewGuid().ToString(),
        Title = title,
        TopicStatus = status
      };
      var row = new ReportTableRow
      {
        RowNumber = number,
        Issue = new Markup { Topic = topic }
      };
      ReportTableBuilder.SyncRowTexts(row);
      return row;
    }

    private static void RunOnStaThread(Action action, int timeoutMs = 5000)
    {
      Exception caught = null;
      var thread = new Thread(() =>
      {
        try
        {
          action();
        }
        catch (Exception ex)
        {
          caught = ex;
        }
        finally
        {
          Dispatcher.CurrentDispatcher.InvokeShutdown();
        }
      });
      thread.SetApartmentState(ApartmentState.STA);
      thread.IsBackground = true;
      thread.Start();

      Assert.True(thread.Join(timeoutMs), "STA dispatcher hung (possible DispatcherPriority.Loaded livelock).");
      if (caught != null)
        throw new AggregateException(caught);
    }

    private static void PumpDispatcherToInput()
    {
      var frame = new DispatcherFrame();
      Dispatcher.CurrentDispatcher.BeginInvoke(
        DispatcherPriority.Input,
        new Action(() => frame.Continue = false));
      Dispatcher.PushFrame(frame);
    }

    [Fact]
    public void RefreshView_DuringEditItem_WithoutFilterOrSort_DoesNotStarveInput()
    {
      RunOnStaThread(() =>
      {
        var row1 = MakeRow(1, "B", "Open");
        var row2 = MakeRow(2, "A", "Closed");
        var rows = new ObservableCollection<ReportTableRow> { row1, row2 };
        var controller = new ReportTableColumnFilterController(rows);

        var editable = (IEditableCollectionView)controller.RowsView;
        editable.EditItem(row1);
        Assert.True(editable.IsEditingItem);

        // Раньше вызов RefreshView во время EditItem запускал вечный цикл на DispatcherPriority.Loaded.
        controller.RefreshView();
        PumpDispatcherToInput();

        Assert.False(controller.HasPendingRefresh);
        editable.CommitEdit();
      });
    }

    [Fact]
    public void RefreshView_DuringEditItem_WithActiveSort_DefersUntilCommitAndFlush()
    {
      RunOnStaThread(() =>
      {
        var row1 = MakeRow(1, "B", "Open");
        var row2 = MakeRow(2, "A", "Closed");
        var rows = new ObservableCollection<ReportTableRow> { row1, row2 };
        var controller = new ReportTableColumnFilterController(rows);

        controller.ToggleColumnSort(ReportTableColumnKind.Title);
        Assert.Equal("A", controller.GetVisibleRows()[0].Issue.Topic.Title);

        var editable = (IEditableCollectionView)controller.RowsView;
        editable.EditItem(row1);

        row1.Issue.Topic.Title = "0";
        ReportTableBuilder.SyncRowTexts(row1);
        controller.RefreshView();

        // Пока EditItem открыт, обновление отложено, но ввод (DispatcherPriority.Input) не блокируется.
        Assert.True(controller.HasPendingRefresh);
        PumpDispatcherToInput();
        Assert.True(controller.HasPendingRefresh);

        // После завершения редактирования строки отложенное обновление применяется.
        editable.CommitEdit();
        controller.FlushPendingRefresh();

        Assert.False(controller.HasPendingRefresh);
        Assert.Equal("0", controller.GetVisibleRows()[0].Issue.Topic.Title);
      });
    }
  }
}
