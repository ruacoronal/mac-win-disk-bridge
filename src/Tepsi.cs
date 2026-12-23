// Görev çubuğunun bildirim alanındaki simge. Yalnızca pencere gizliyken, yani sürücüler arka planda bağlıyken görünür.
using System;
using System.Drawing;
using System.Windows.Forms;

namespace MacWinDiskBridge
{
    public interface ITepsi : IDisposable
    {
        void Goster(string metin, string ac, string kapat);
        void Gizle();
        /// <summary>Pencere gizliyken kullanıcının bilmesi gereken bir şey oldu.</summary>
        void Haber(string metin);
    }

    class Tepsi : ITepsi
    {
        readonly Action ac, kapat;
        NotifyIcon simge;

        public Tepsi(Action ac, Action kapat) { this.ac = ac; this.kapat = kapat; }

        public void Goster(string metin, string acMetni, string kapatMetni)
        {
            Gizle();
            var m = new ContextMenuStrip();
            m.Items.Add(acMetni, null, (s, e) => ac());
            m.Items.Add(kapatMetni, null, (s, e) => kapat());
            using (var a = typeof(Tepsi).Assembly.GetManifestResourceStream("app.ico"))
                simge = new NotifyIcon
                {
                    Icon = new Icon(a, SystemInformation.SmallIconSize), ContextMenuStrip = m,
                    Text = metin.Length > 63 ? metin.Substring(0, 62) + "…" : metin, Visible = true       // Windows sınırı
                };
            simge.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) ac(); };
        }

        public void Gizle()
        {
            if (simge == null) return;
            simge.Visible = false;
            simge.ContextMenuStrip.Dispose();
            simge.Icon.Dispose();
            simge.Dispose();
            simge = null;
        }

        public void Haber(string metin)
        {
            if (simge == null) return;
            simge.ShowBalloonTip(10000, Uygulama.Ad, metin.Length > 250 ? metin.Substring(0, 249) + "…" : metin, ToolTipIcon.Warning);
        }

        public void Dispose() { Gizle(); }
    }
}
