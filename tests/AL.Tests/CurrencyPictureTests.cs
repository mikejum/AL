using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AL.Services;
using Xunit;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class CurrencyPictureTests
{
    [Fact]
    public void Валюта_задаёт_картинку_новому_названию_и_сохраняет_пользовательскую()
        => UiThread.Run(() =>
        {
            var dir = Path.Combine(Path.GetTempPath(), "AL-currency-pics-" + Guid.NewGuid().ToString("N"));
            var oldFolder = ObjectPictures.Folder;
            var declined = UserSettings.Current.PicturesDeclined.ToList();
            Directory.CreateDirectory(dir);
            try
            {
                UserSettings.Current.PicturesDeclined.Clear();
                ObjectPictures.Init(Path.Combine(dir, "base.accdb"));
                var coin = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, new byte[] { 50, 100, 150, 255 }, 4);
                ObjectPictures.Save("Тестовая валюта", coin);
                ObjectPictures.AdoptCurrency("Наличность", "Тестовая валюта");
                Assert.Equal(File.ReadAllBytes(ObjectPictures.PathOf("Тестовая валюта")),
                    File.ReadAllBytes(ObjectPictures.PathOf("Наличность")));
                var custom = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, new byte[] { 100, 10, 20, 255 }, 4);
                ObjectPictures.Save("Наличность", custom);
                var before = File.ReadAllBytes(ObjectPictures.PathOf("Наличность"));
                ObjectPictures.AdoptCurrency("Наличность", "Тестовая валюта");
                Assert.Equal(before, File.ReadAllBytes(ObjectPictures.PathOf("Наличность")));
                ObjectPictures.Delete("Наличность");
                ObjectPictures.AdoptCurrency("Наличность", "Тестовая валюта");
                Assert.False(File.Exists(ObjectPictures.PathOf("Наличность")));
            }
            finally
            {
                UserSettings.Current.PicturesDeclined = declined;
                if (!string.IsNullOrEmpty(oldFolder))
                    ObjectPictures.Init(Path.Combine(Path.GetDirectoryName(oldFolder)!, "base.accdb"));
                Directory.Delete(dir, true);
            }
        });
}