using System.Runtime.Versioning;
using System.Text;
using Android.Content;
using Android.Provider;
using Application = Android.App.Application;
using Environment = Android.OS.Environment;

namespace ZarobitokApp.Platforms.Android;

/// <summary>
/// Пише файл у спільну папку «Завантаження» через MediaStore: дозволів не треба, файл видно
/// у файловому менеджері й він лишається після видалення застосунку. Лише Android 10+.
/// </summary>
[SupportedOSPlatform("android29.0")]
public static class DownloadsWriter
{
    public static void WriteText(string fileName, string mimeType, string content)
    {
        var resolver = Application.Context.ContentResolver
            ?? throw new IOException("ContentResolver is unavailable.");

        // Поки IsPending = 1, недописаний файл не видно іншим застосункам.
        using var values = new ContentValues();
        values.Put(MediaStore.IMediaColumns.DisplayName, fileName);
        values.Put(MediaStore.IMediaColumns.MimeType, mimeType);
        values.Put(MediaStore.IMediaColumns.RelativePath, Environment.DirectoryDownloads);
        values.Put(MediaStore.IMediaColumns.IsPending, 1);

        var uri = resolver.Insert(MediaStore.Downloads.ExternalContentUri, values)
            ?? throw new IOException("MediaStore did not create the file.");

        try
        {
            using (var stream = resolver.OpenOutputStream(uri) ?? throw new IOException("Cannot open the file."))
            {
                var bytes = Encoding.UTF8.GetBytes(content);
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush();
            }

            using var done = new ContentValues();
            done.Put(MediaStore.IMediaColumns.IsPending, 0);
            if (resolver.Update(uri, done, null, null) == 0) throw new IOException("Cannot finish the file.");
        }
        catch
        {
            resolver.Delete(uri, null, null);   // не лишати обрізану копію
            throw;
        }
    }
}
