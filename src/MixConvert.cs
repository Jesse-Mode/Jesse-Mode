using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace JesseMode
{
    // One Sound's "convert to MP3": the user picks a clip (video or sound), chooses where to save, and gets its sound as an MP3.
    // It runs away from the window; pressing the button again while it works stops it and leaves no file.
    partial class MainUi
    {
        const string ConvertExt = "*.mp4;*.mov;*.mkv;*.avi;*.wmv;*.webm;*.m4v;*.3gp;*.mp3;*.wav;*.m4a;*.aac;*.wma;*.flac;*.ogg;*.opus";
        Button mixConvBtn; volatile bool mixConvStop; bool mixConverting;

        Button MixConvertButton()
        {
            var b = new Button { Content = L.T("تحويل إلى MP3"), MinWidth = 124, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0), ToolTip = L.T("اختر مقطع فيديو أو صوت وحوّله إلى ملف MP3") };
            b.Click += delegate { if (mixConverting) { mixConvStop = true; return; } MixConvert(); };
            mixConvBtn = b; Action face = delegate { if (!mixConverting) b.Content = WithLock("تحويل إلى MP3"); }; face(); proFaces.Add(face); return b;
        }

        void MixConvert()
        {
            if (!Pro.On) { ProOffer(L.T("تحويل إلى MP3")); return; }
            var open = new Microsoft.Win32.OpenFileDialog { Title = L.T("اختر مقطعًا لتحويله إلى MP3"), Filter = L.T("مقاطع الفيديو والصوت") + "|" + ConvertExt + "|" + L.T("كل الملفات") + "|*.*" };
            if (open.ShowDialog(w) != true) return;
            string src = open.FileName;
            var save = new Microsoft.Win32.SaveFileDialog { Title = L.T("احفظ ملف MP3"), Filter = "MP3|*.mp3", DefaultExt = ".mp3", FileName = System.IO.Path.GetFileNameWithoutExtension(src) + ".mp3", InitialDirectory = System.IO.Path.GetDirectoryName(src) };
            if (save.ShowDialog(w) != true) return;
            string dst = save.FileName;
            if (string.Equals(System.IO.Path.GetFullPath(dst), System.IO.Path.GetFullPath(src), StringComparison.OrdinalIgnoreCase)) { ShowToast(L.T("اختر اسمًا غير اسم الملف الأصلي.")); return; }

            mixConverting = true; mixConvStop = false; mixConvBtn.Content = L.T("جارٍ التحويل…"); mixConvBtn.ToolTip = L.T("اضغط لإيقاف التحويل");
            int shown = -1;
            Task.Factory.StartNew(delegate
            {
                string bad = null; bool stopped = false;
                try
                {
                    Decoder.ToMp3(src, dst, 192, delegate(double p)
                    {
                        int pct = (int)(p * 100); if (pct == shown) return; shown = pct; // the window only hears about whole percents
                        w.Dispatcher.BeginInvoke(new Action(delegate { if (mixConverting && !mixConvStop) mixConvBtn.Content = L.T("جارٍ التحويل…") + " " + pct + "%"; }));
                    }, delegate { return mixConvStop; });
                }
                catch (OperationCanceledException) { stopped = true; }
                catch (UnauthorizedAccessException) { bad = L.T("لا توجد صلاحية للحفظ في هذا المكان. اختر مجلدًا آخر."); }
                catch (FileNotFoundException) { bad = L.T("الملف غير موجود."); }
                catch (OutOfMemoryException) { bad = L.T("الملف كبير جدًا."); }
                catch (Exception e) { Program.Log(e); bad = L.T("تعذّر تحويل هذا المقطع. قد لا يحتوي على صوت، أو صيغته غير مدعومة."); }
                w.Dispatcher.BeginInvoke(new Action(delegate
                {
                    mixConverting = false; mixConvBtn.Content = WithLock("تحويل إلى MP3"); mixConvBtn.ToolTip = L.T("اختر مقطع فيديو أو صوت وحوّله إلى ملف MP3");
                    if (stopped) ShowToast(L.T("تم إيقاف التحويل."));
                    else if (bad != null) ShowToast(L.T("لم يتم التحويل: ") + bad);
                    else ShowToast(L.T("تم التحويل: ") + System.IO.Path.GetFileName(dst));
                }));
            });
        }
    }
}
