using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Threading;

namespace Bcfier.Data.Utils
{
  /// <summary>
  /// Тикает раз в ~45 с, чтобы relative-даты в биндингах обновлялись без переоткрытия отчёта.
  /// </summary>
  public sealed class RelativeDateClock : INotifyPropertyChanged
  {
    public static RelativeDateClock Instance { get; } = new RelativeDateClock();

    private readonly DispatcherTimer _timer;
    private int _subscribers;
    private long _tick;

    private RelativeDateClock()
    {
      _timer = new DispatcherTimer(DispatcherPriority.Background)
      {
        Interval = TimeSpan.FromSeconds(45)
      };
      _timer.Tick += (_, __) => Tick++;
    }

    /// <summary>Счётчик тиков; изменение уведомляет MultiBinding.</summary>
    public long Tick
    {
      get => _tick;
      private set
      {
        if (_tick == value)
          return;
        _tick = value;
        OnPropertyChanged();
      }
    }

    public event PropertyChangedEventHandler PropertyChanged;

    /// <summary>Подключить панель; таймер стартует при первом подписчике.</summary>
    public void Start()
    {
      _subscribers++;
      if (_subscribers == 1 && !_timer.IsEnabled)
      {
        Tick++;
        _timer.Start();
      }
    }

    /// <summary>Отключить панель; таймер останавливается, когда подписчиков не осталось.</summary>
    public void Stop()
    {
      if (_subscribers <= 0)
        return;

      _subscribers--;
      if (_subscribers == 0 && _timer.IsEnabled)
        _timer.Stop();
    }

    private void OnPropertyChanged([CallerMemberName] string name = null)
    {
      PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
  }
}
