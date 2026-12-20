using System;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;

namespace GardenZukan
{
    /// <summary>
    /// 写真の文字を読む（Windows 10 / 11 に入っている OCR を使う）。
    /// Windows の部品は実行時に探して呼ぶので、ビルドに追加の部品はいらない。使えない環境では null を返す。
    /// </summary>
    public static class Ocr
    {
        static Type T(string name) => Type.GetType(name + ", Windows, ContentType=WindowsRuntime", false);

        public static bool Available
        {
            get { try { return T("Windows.Media.Ocr.OcrEngine") != null; } catch { return false; } }
        }

        public static Task<string> ReadAsync(string imagePath) => Task.Run(() =>
        {
            try { return Read(imagePath); } catch { return null; }
        });

        static object Await(object asyncOp, Type resultType)
        {
            // IAsyncOperation<T> を System.Runtime.WindowsRuntime の AsTask で待つ（T は COM の型から推し量れないので渡す）
            var asm = Assembly.Load("System.Runtime.WindowsRuntime, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089");
            var ext = asm.GetType("System.WindowsRuntimeSystemExtensions");
            var asTask = ext.GetMethods().First(m => m.Name == "AsTask" && m.IsGenericMethod && m.GetParameters().Length == 1
                && m.GetParameters()[0].ParameterType.Name == "IAsyncOperation`1");
            var task = (Task)asTask.MakeGenericMethod(resultType).Invoke(null, new[] { asyncOp });
            task.Wait();
            return task.GetType().GetProperty("Result").GetValue(task);
        }

        static string Read(string path)
        {
            var engineType = T("Windows.Media.Ocr.OcrEngine");
            if (engineType == null) return null;
            var storageFile = T("Windows.Storage.StorageFile");
            var file = Await(storageFile.GetMethod("GetFileFromPathAsync").Invoke(null, new object[] { System.IO.Path.GetFullPath(path) }), storageFile);
            var accessMode = T("Windows.Storage.FileAccessMode");
            var streamIface = T("Windows.Storage.Streams.IRandomAccessStream");
            var stream = Await(storageFile.GetMethod("OpenAsync", new[] { accessMode }).Invoke(file, new[] { Enum.ToObject(accessMode, 0) }), streamIface);
            var decoderType = T("Windows.Graphics.Imaging.BitmapDecoder");
            var decoder = Await(decoderType.GetMethod("CreateAsync", new[] { streamIface }).Invoke(null, new[] { stream }), decoderType);
            var bitmap = Await(decoderType.GetMethod("GetSoftwareBitmapAsync", Type.EmptyTypes).Invoke(decoder, null), T("Windows.Graphics.Imaging.SoftwareBitmap"));
            // 日本語で読む（なければ利用者の言語）
            var langType = T("Windows.Globalization.Language");
            object engine = null;
            try
            {
                var ja = Activator.CreateInstance(langType, "ja");
                engine = engineType.GetMethod("TryCreateFromLanguage").Invoke(null, new[] { ja });
            }
            catch { }
            if (engine == null) engine = engineType.GetMethod("TryCreateFromUserProfileLanguages").Invoke(null, null);
            if (engine == null) return null;
            var result = Await(engineType.GetMethod("RecognizeAsync").Invoke(engine, new[] { bitmap }), T("Windows.Media.Ocr.OcrResult"));
            var lines = (System.Collections.IEnumerable)T("Windows.Media.Ocr.OcrResult").GetProperty("Lines").GetValue(result);
            var lineText = T("Windows.Media.Ocr.OcrLine").GetProperty("Text");
            var sb = new System.Text.StringBuilder();
            foreach (var line in lines) sb.AppendLine((string)lineText.GetValue(line));
            (stream as IDisposable)?.Dispose();
            return sb.ToString();
        }
    }
}
