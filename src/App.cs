using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Timer = System.Windows.Forms.Timer;

namespace DeskTodo
{
    sealed class App : ApplicationContext
    {
        const int EdgeMargin = 28, ButtonGap = 14;

        Settings settings = Settings.Load();
        List<Feed> feeds = Cache.Load();

        readonly BoardWindow boardWindow = new BoardWindow();
        readonly ButtonWindow button = new ButtonWindow();
        readonly DesktopLayer layer;
        readonly NotifyIcon tray;
        readonly Timer syncTimer = new Timer(), relayout = new Timer { Interval = 400 }, resume = new Timer { Interval = 6000 };

        ButtonFace face;
        SettingsForm form;
        Popup menu;
        bool syncing, syncAgain;
        DateTime lastSync = DateTime.MinValue; // UTC

        public App(bool startedByWindows)
        {
            Startup.KeepPath();
            if (settings.TasksKey == "")
            {
                settings.TasksKey = Guid.NewGuid().ToString("N"); // 구글 할 일 스크립트와 나눠 가질 열쇠
                settings.Save();
            }
            Draw();
            layer = new DesktopLayer(boardWindow, button);
            layer.Check();
            layer.DesktopShown += delegate { if ((DateTime.UtcNow - lastSync).TotalSeconds > 60) Sync(); };
            layer.Tick += delegate
            {
                if (DateTime.Today != drawnDay) { Draw(); Sync(); }
                else if (drawn == null) Draw(); // 잠금 화면 등으로 그리지 못했으면 다시
            };
            layer.OtherAppActivated += delegate { if (menu != null) menu.Close(); };

            button.Clicked += ShowMenu;
            button.HoverChanged += PaintButton;
            button.ScreenChanged += delegate { relayout.Stop(); relayout.Start(); };
            button.Resumed += delegate { resume.Stop(); resume.Start(); };
            button.SettingsRequested += ShowSettings;

            relayout.Tick += delegate { relayout.Stop(); Draw(); layer.Check(); };
            resume.Tick += delegate { resume.Stop(); Draw(); Sync(); };

            tray = new NotifyIcon { Icon = AppIcon.Get(SystemInformation.SmallIconSize), Text = "바탕화면 할 일", Visible = true };
            tray.MouseUp += delegate { OpenMenu(Cursor.Position); };

            syncTimer.Tick += delegate { Sync(); };
            StartSyncTimer();
            Sync();
            if (!settings.HasSources && !startedByWindows) SynchronizationContext.Current.Post(delegate { ShowSettings(); }, null);
        }

        void StartSyncTimer()
        {
            // 부팅 직후처럼 아직 인터넷이 안 붙었으면 1분마다 다시 시도한다
            bool offline = feeds.Any(f => f.Error == SourceException.Offline && !settings.Hidden.Contains(f.Id));
            syncTimer.Stop();
            syncTimer.Interval = offline ? 60000 : settings.RefreshMinutes * 60000;
            syncTimer.Start();
        }

        // ---------- 받아 오기 ----------

        async void Sync()
        {
            if (!settings.HasSources) return;
            if (syncing) { syncAgain = true; return; }
            syncing = true;
            lastSync = DateTime.UtcNow;
            try
            {
                do
                {
                    syncAgain = false;
                    var snapshot = settings.Clone();
                    var before = feeds;
                    var fresh = await Task.Run(() => Sources.FetchAll(snapshot, before, DateTime.Today));
                    if (syncAgain) continue; // 그사이 설정이 바뀌었으면 다시 받는다
                    feeds = fresh;
                    Cache.Save(feeds);
                } while (syncAgain);
            }
            catch (Exception ex) { Log.Write("동기화 실패", ex); }
            finally { syncing = false; }
            StartSyncTimer();
            Draw();
            UpdateRefreshRow();
        }

        // ---------- 그리기 ----------

        Screen TargetScreen { get { return Screen.AllScreens.FirstOrDefault(s => s.DeviceName == settings.Screen) ?? Screen.PrimaryScreen; } }

        string drawn;
        DateTime drawnDay;

        void Draw()
        {
            try { DrawIfChanged(); }
            catch (Win32Exception ex) { drawn = null; Log.Write("그리기 실패", ex); }
        }

        void DrawIfChanged()
        {
            var area = TargetScreen.WorkingArea;
            float scale = Native.ScaleAt(new Point(area.X + area.Width / 2, area.Y + area.Height / 2));
            var now = DateTime.Now;
            bool newDay = now.Date != drawnDay;
            drawnDay = now.Date;
            var sections = Timeline.Build(feeds, settings, now);
            var notices = Notices();
            string hint = settings.HasSources ? null : "아직 연결된 캘린더가 없어요.\n오른쪽 아래 [표시 항목] 버튼을 누르고\n[설정]에서 연결해 주세요.";

            // 보이는 내용이 그대로면 아무것도 그리지 않는다
            string key = string.Join("\n", new[] { area.ToString(), scale.ToString(), now.Date.ToString("d"), hint, settings.Side, settings.TextPercent + "," + settings.PanelPercent + "," + settings.HeightPercent }
                .Concat(notices)
                .Concat(sections.SelectMany(s => new[] { s.Title + s.Note + s.Empty }.Concat(s.Rows.Select(r => r.Time + "|" + r.Title + "|" + r.Dot.ToArgb() + r.Faded)))));
            if (key == drawn) return;

            if (face != null) face.Dispose();
            face = new ButtonFace(scale);
            int edge = (int)(EdgeMargin * scale);
            PaintButtonAt(new Rectangle(area.Right - edge - face.Size.Width, area.Bottom - edge - face.Size.Height, face.Size.Width, face.Size.Height));

            var board = new Board(scale, settings.TextPercent, settings.PanelPercent);
            int room = area.Height - 2 * edge - (settings.Side == "right" ? face.Size.Height + (int)(ButtonGap * scale) : 0);
            board.Measure(now, sections, notices, hint, Math.Min(room, area.Height * settings.HeightPercent / 100));
            int w = Math.Min(board.Size.Width, area.Width - 2 * edge);
            int x = settings.Side == "left" ? area.X + edge : settings.Side == "center" ? area.X + (area.Width - w) / 2 : area.Right - edge - w;
            boardWindow.Show(board, new Point(x, area.Y + edge), w, newDay);
            drawn = key;
        }

        void PaintButtonAt(Rectangle r) { button.Present(r, g => face.Paint(g, button.Hover)); }
        void PaintButton() { PaintButtonAt(button.Bounds); }

        List<string> Notices()
        {
            var bad = feeds.Where(f => f.Error != null && !settings.Hidden.Contains(f.Id)).ToList();
            if (bad.Count == 0) return new List<string>();
            if (bad.All(f => f.Error == SourceException.Offline))
            {
                var at = bad.Min(f => f.At);
                return new List<string> { SourceException.Offline + (at == null ? "" : " · " + Ago(at.Value) + " 내용") };
            }
            return bad.Select(f => f.Name + ": " + f.Error).Distinct().ToList();
        }

        static string Ago(DateTime utc)
        {
            var t = utc.ToLocalTime();
            return t.Date == DateTime.Today ? t.ToString("HH:mm") : t.Month + "/" + t.Day + " " + t.ToString("HH:mm");
        }

        // ---------- 메뉴 ----------

        void ShowMenu()
        {
            if (menu != null) { menu.Close(); return; }
            var b = button.Bounds;
            OpenMenu(new Point(b.Right, b.Top - 6));
        }

        void OpenMenu(Point corner)
        {
            if (menu != null) { menu.Close(); return; }
            menu = new Popup(MenuRows(), corner);
            menu.Closed += delegate { menu = null; refreshRow = null; };
            menu.Open();
        }

        PopupRow refreshRow;

        List<PopupRow> MenuRows()
        {
            var rows = new List<PopupRow>();
            if (feeds.Count > 0 && settings.HasSources)
            {
                rows.Add(new PopupRow { Label = "보여 줄 것", Enabled = false });
                for (int i = 0; i < feeds.Count; i++)
                {
                    string id = feeds[i].Id;
                    rows.Add(new PopupRow
                    {
                        Label = feeds[i].Name, Note = feeds[i].Error != null ? "연결 안 됨" : feeds[i].Kind, Mark = Mark.Box, Color = Theme.Dot(i), On = !settings.Hidden.Contains(id), Stay = true,
                        Click = r =>
                        {
                            r.On = !r.On;
                            if (r.On) settings.Hidden.Remove(id); else settings.Hidden.Add(id);
                            Changed(r.On);
                        }
                    });
                }
                rows.Add(PopupRow.Separator());
                rows.Add(new PopupRow { Label = "기한 지난 할 일", Mark = Mark.Box, On = settings.ShowOverdue, Stay = true, Click = r => { r.On = settings.ShowOverdue = !r.On; Changed(false); } });
                rows.Add(new PopupRow { Label = "날짜 없는 할 일", Mark = Mark.Box, On = settings.ShowUndated, Stay = true, Click = r => { r.On = settings.ShowUndated = !r.On; Changed(false); } });
                rows.Add(PopupRow.Separator());

                rows.Add(new PopupRow { Label = "기간", Enabled = false });
                var ranges = new List<PopupRow>();
                foreach (var range in new[] { new { Days = 1, Text = "오늘만" }, new { Days = 3, Text = "3일" }, new { Days = 7, Text = "일주일" }, new { Days = 30, Text = "한 달" } })
                    ranges.Add(new PopupRow
                    {
                        Label = range.Text, Mark = Mark.Radio, On = settings.Days == range.Days, Stay = true,
                        Click = r =>
                        {
                            settings.Days = range.Days;
                            foreach (var other in ranges) other.On = other == r;
                            Changed(false);
                        }
                    });
                rows.AddRange(ranges);
                rows.Add(PopupRow.Separator());
                rows.Add(refreshRow = new PopupRow { Label = "지금 새로고침", Stay = true, Click = r => { Sync(); UpdateRefreshRow(); } });
                UpdateRefreshRow();
            }
            rows.Add(new PopupRow { Label = "설정", Click = r => ShowSettings() });
            rows.Add(new PopupRow { Label = "종료", Click = r => { if (form != null) form.DialogResult = DialogResult.Cancel; ExitThread(); } });
            return rows;
        }

        void UpdateRefreshRow()
        {
            if (refreshRow == null) return;
            var at = feeds.Where(f => !settings.Hidden.Contains(f.Id)).Max(f => f.At);
            refreshRow.Note = syncing ? "받는 중" : at == null ? "" : Ago(at.Value);
            if (menu != null) menu.Redraw();
        }

        void Changed(bool fetch)
        {
            settings.Save();
            Draw();
            if (fetch) Sync();
        }

        // ---------- 설정 ----------

        void ShowSettings()
        {
            if (form != null) { form.Activate(); return; }
            using (form = new SettingsForm(settings.Clone()))
            {
                form.ShowDialog();
                if (form.DialogResult == DialogResult.OK)
                {
                    // 창이 떠 있는 동안 버튼 메뉴에서 바꾼 것은 그대로 살린다
                    var next = form.Result;
                    next.Hidden = settings.Hidden;
                    next.Days = settings.Days;
                    next.ShowOverdue = settings.ShowOverdue;
                    next.ShowUndated = settings.ShowUndated;
                    settings = next;
                    settings.Save();
                    StartSyncTimer();
                    Draw();
                    Sync();
                }
            }
            form = null;
        }

        protected override void ExitThreadCore()
        {
            tray.Visible = false;
            tray.Dispose();
            layer.Dispose();
            if (menu != null) menu.Dispose();
            boardWindow.Dispose();
            button.Dispose();
            base.ExitThreadCore();
        }
    }
}
