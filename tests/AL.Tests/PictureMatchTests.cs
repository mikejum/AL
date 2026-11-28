using System.IO;
using AL.Services;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 468 (решения пользователя, 24.10.2026): у названия без своей картинки подбирается похожая – «ё» = «е», разница в конечной
/// «ы», совпадение первого слова (не прилагательного) – и копируется под названием объекта; очищенная иконка сама не возвращается.
/// </summary>
[Collection("Настройки программы")]
public sealed class PictureMatchTests
{
    private static readonly string[] Pictures = { "Лён", "Помидор", "Огурцы", "Яблоко раннее", "Яблоко зелёное сочное", "Красное вино" };

    [Theory]
    [InlineData("Лен", "Лён")]
    [InlineData("лён", "Лён")]
    [InlineData("Помидоры", "Помидор")]
    [InlineData("Огурец", null)]
    [InlineData("Яблоко", "Яблоко раннее")]
    [InlineData("Яблоко красное", "Яблоко раннее")]
    [InlineData("Красное яблоко", null)]
    [InlineData("Красное", null)]
    [InlineData("Груша", null)]
    public void Правила(string name, string? expected)
        => Assert.Equal(expected, PictureMatch.Find(name, Pictures));

    [Fact]
    public void Прилагательное_первым_словом_не_подбирается()
    {
        Assert.Null(PictureMatch.Find("Синий карандаш", new[] { "Синий шарф" }));
        Assert.Null(PictureMatch.Find("Большая ложка", new[] { "Большая тарелка" }));
        Assert.Null(PictureMatch.Find("Белый хлеб", new[] { "Белый сыр" }));
        Assert.Null(PictureMatch.Find("Простой карандаш", new[] { "Простой стул" }));
        Assert.Null(PictureMatch.Find("Старые часы", new[] { "Старые туфли" }));
        Assert.Equal("Синий шарф", PictureMatch.Find("Синий шарф", new[] { "Синий шарф" }));   // само название – своё
    }

    [Fact]
    public void Копируется_под_названием_очищенная_не_возвращается()
        => UiThread.Run(() =>
        {
            var dir = Path.Combine(Path.GetTempPath(), "AL-pics-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            var declined = UserSettings.Current.PicturesDeclined.ToList();
            try
            {
                ObjectPictures.Init(Path.Combine(dir, "base.accdb"));
                var image = System.Windows.Media.Imaging.BitmapSource.Create(
                    2, 2, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, new byte[16], 8);
                ObjectPictures.Save("Яблоко раннее", image);

                Assert.True(ObjectPictures.Exists("Яблоко"));
                Assert.True(File.Exists(ObjectPictures.PathOf("Яблоко")));            // копия под названием объекта
                Assert.NotNull(ObjectPictures.Load("Яблоко"));
                Assert.False(ObjectPictures.Exists("Груша"));

                Assert.True(ObjectPictures.Delete("Яблоко"));                         // очистили иконку
                Assert.False(ObjectPictures.Exists("Яблоко"));                        // похожая сама не вернулась
                Assert.False(File.Exists(ObjectPictures.PathOf("Яблоко")));

                ObjectPictures.Save("Яблоко", image);                                 // поставили свою – отказ снят
                Assert.DoesNotContain("яблоко", UserSettings.Current.PicturesDeclined);
            }
            finally
            {
                UserSettings.Current.PicturesDeclined = declined;
                Directory.Delete(dir, true);
            }
        });
}
