using System.IO;
using System.Reflection;
using System.Windows.Threading;
using AL.Data;
using AL.Services;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 192 (просьба пользователя, 09.10.2026: «иногда замирает примерно на минуту – настройте логи»): сторож зависаний
/// окна (<see cref="UiFreezeWatch"/>). Поток окна занят дольше двух секунд – в AL.log «!!! ЗАВИСАНИЕ» с тем, что выполняет
/// поток окна, и с идущим обращением к базе; окно ожило – «!!! ОЖИЛО» с длительностью.
/// </summary>
[Collection("Настройки программы")]
public sealed class UiFreezeWatchTests
{
    private readonly ITestOutputHelper _out;

    public UiFreezeWatchTests(ITestOutputHelper output) => _out = output;

    [Fact]
    public void Зависание_окна_записывается_в_журнал()
    {
        var log = DebugLog.Locations.Split(Environment.NewLine).First();
        var before = File.Exists(log) ? new FileInfo(log).Length : 0L;
        var begin = typeof(DbCounter).GetMethod("Begin", BindingFlags.Static | BindingFlags.NonPublic)!;
        var end = typeof(DbCounter).GetMethod("End", BindingFlags.Static | BindingFlags.NonPublic)!;

        UiThread.Run(() =>
        {
            UiFreezeWatch.Start(Dispatcher.CurrentDispatcher);
            UiThread.DoEvents();
            Thread.Sleep(1200);   // сторож успел постучаться и получить ответ
            UiThread.DoEvents();

            Dispatcher.CurrentDispatcher.Invoke(() =>
            {
                begin.Invoke(null, new object[] { "SELECT * FROM [Тест зависания]" });
                Thread.Sleep(3500);   // окно «замерло»
                end.Invoke(null, null);
            }, DispatcherPriority.Normal);

            for (var i = 0; i < 4; i++)
            {
                UiThread.DoEvents();
                Thread.Sleep(300);
            }
        });

        Thread.Sleep(300);
        string tail;
        using (var stream = new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            stream.Seek(before, SeekOrigin.Begin);
            tail = new StreamReader(stream, System.Text.Encoding.UTF8).ReadToEnd();
        }

        _out.WriteLine(tail);
        var freeze = tail.Split('\n').FirstOrDefault(l => l.Contains("!!! ЗАВИСАНИЕ: окно не отвечает"));
        Assert.NotNull(freeze);
        Assert.Contains("SELECT * FROM [Тест зависания]", freeze);
        Assert.Contains("поток окна:", freeze);
        Assert.Contains("(окна)", freeze);   // запрос идёт в потоке окна
        Assert.Contains("!!! ОЖИЛО: окно молчало", tail);
    }
}
