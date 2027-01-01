using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DeskTodo
{
    sealed class SettingsForm : Form
    {
        const int ContentWidth = 500;
        static readonly Color Good = Color.FromArgb(22, 121, 70), Bad = Color.FromArgb(190, 50, 40), Quiet = Color.FromArgb(95, 99, 108);

        public Settings Result { get; private set; }

        readonly TabControl tabs = new TabControl { Dock = DockStyle.Fill, Padding = new Point(14, 5) };
        readonly TextBox calendars = Multiline(96), token = new TextBox { Width = 390, UseSystemPasswordChar = true }, tasksUrl = new TextBox { Width = ContentWidth };
        readonly CheckedListBox notion = new CheckedListBox { Width = ContentWidth, Height = 196, CheckOnClick = true, IntegralHeight = false };
        readonly FlowLayoutPanel calendarStatus = Status(), notionStatus = Status(), tasksStatus = Status();
        readonly ComboBox side = Combo(), screen = Combo(), height = Combo(), text = Combo(), refresh = Combo();
        readonly TrackBar panel = new TrackBar { Minimum = 0, Maximum = 100, TickFrequency = 10, SmallChange = 5, LargeChange = 10, Width = 240, AutoSize = false, Height = 32, BackColor = SystemColors.Window };
        readonly CheckBox autorun = new CheckBox { Text = "윈도우를 켤 때 자동으로 실행", AutoSize = true };
        readonly Button save = new Button { Text = "저장", Width = 92, Height = 30 }, load = Small("불러오기");
        TabPage notionTab;
        bool loaded;
        bool busy; // 확인 중에 또 누르는 것을 막는다. 버튼을 끄면 초점이 [취소]로 넘어가서 쓰지 않는다

        sealed class Choice
        {
            public string Text;
            public object Value;
            public override string ToString() { return Text; }
        }

        public SettingsForm(Settings settings)
        {
            Result = settings;
            SuspendLayout();
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Malgun Gothic", 9f);
            Text = "바탕화면 할 일 설정";
            Icon = AppIcon.Get(SystemInformation.IconSize);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(560, 510);

            var cancel = new Button { Text = "취소", Width = 92, Height = 30, DialogResult = DialogResult.Cancel };
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = 50, Padding = new Padding(10, 8, 10, 8) };
            buttons.Controls.AddRange(new Control[] { cancel, save });
            save.Click += delegate { Save(); };
            CancelButton = cancel;

            tabs.TabPages.AddRange(new[] { CalendarTab(), notionTab = NotionTab(), TasksTab(), ScreenTab() });
            Controls.Add(tabs);
            Controls.Add(buttons);
            Fill();
            ResumeLayout(true);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Activate();
        }

        // ---------- 탭 ----------

        TabPage CalendarTab()
        {
            var check = Small("연결 확인");
            check.Click += delegate { CheckCalendars(); };
            return Page("구글 캘린더",
                Para("1.  아래 버튼으로 구글 캘린더 설정을 엽니다.\n" +
                     "2.  왼쪽 '내 캘린더의 설정'에서 보여 줄 캘린더를 누릅니다.\n" +
                     "3.  '캘린더 통합'까지 내려가 'iCal 형식의 비공개 주소'를 복사합니다.\n" +
                     "4.  아래 칸에 붙여 넣습니다. 캘린더가 여러 개면 한 줄에 하나씩 넣습니다."),
                Link("구글 캘린더 설정 열기", "https://calendar.google.com/calendar/r/settings"),
                Space(6), calendars,
                Para("iCal(.ics) 주소를 주는 다른 캘린더도 여기에 넣으면 됩니다.", Quiet),
                check, calendarStatus);
        }

        TabPage NotionTab()
        {
            load.Click += async delegate { await LoadNotion(); };
            tabs.SelectedIndexChanged += async delegate { if (tabs.SelectedTab == notionTab && !loaded && token.Text.Trim() != "") await LoadNotion(); };
            load.Margin = new Padding(8, 0, 0, 0);
            var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 4, 0, 6) };
            token.Margin = new Padding(3, 1, 0, 0);
            row.Controls.AddRange(new Control[] { token, load });
            return Page("노션",
                Para("1.  아래 버튼으로 노션 개발자 페이지를 열어 새 연결을 만듭니다. 인증 방식은 API 토큰입니다.\n" +
                     "2.  '콘텐츠 사용 권한' 탭의 [편집 권한]에서 보여 줄 페이지나 데이터베이스를 고릅니다.\n" +
                     "3.  '구성' 탭의 API 토큰을 복사해 아래에 붙여 넣고 [불러오기]를 누릅니다."),
                Link("노션 개발자 페이지 열기", "https://app.notion.com/developers/connections"),
                row, notionStatus, notion, Space(2),
                Para("페이지는 체크 안 된 체크박스만 보여 줍니다. 체크박스가 없는 페이지는 적힌 글을 한 줄씩 보여 줍니다.", Quiet));
        }

        TabPage TasksTab()
        {
            var copy = Small("스크립트 복사");
            copy.Click += delegate
            {
                try { Clipboard.SetText(Sources.TasksScript(Result.TasksKey)); Show(tasksStatus, "복사했습니다. Apps Script에 붙여 넣으세요.", Good); }
                catch (ExternalException) { Show(tasksStatus, "다른 프로그램이 클립보드를 쓰고 있습니다. 다시 눌러 주세요.", Bad); }
            };
            var check = Small("연결 확인");
            check.Click += delegate { CheckTasks(); };
            var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 2, 0, 8) };
            row.Controls.AddRange(new Control[] { copy, Link("Apps Script 열기", "https://script.google.com/home") });
            return Page("구글 할 일",
                Para("구글 캘린더에서 '할 일'로 만든 항목은 iCal 주소에 들어 있지 않아 따로 연결합니다.\n쓰지 않으면 비워 두세요.", Quiet),
                Para("1.  [스크립트 복사]를 누르고 Apps Script를 엽니다.\n" +
                     "2.  새 프로젝트를 만들고, 원래 있던 코드를 지운 뒤 붙여 넣고 저장합니다.\n" +
                     "3.  왼쪽 '서비스' 옆의 +를 눌러 Google Tasks API를 추가합니다.\n" +
                     "4.  배포 > 새 배포 > 웹 앱을 고릅니다. 실행은 '나', 액세스 권한은 '모든 사용자'로 합니다.\n" +
                     "5.  '확인하지 않은 앱' 경고는 직접 만든 스크립트라서 나옵니다. 고급을 눌러 계속합니다.\n" +
                     "6.  배포하고 나온 웹 앱 URL을 아래에 붙여 넣습니다."),
                row, tasksUrl, Space(4), check, tasksStatus);
        }

        TabPage ScreenTab()
        {
            var grid = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Margin = new Padding(0, 6, 0, 10) };
            Action<string, Control> add = (label, control) =>
            {
                grid.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 0, 24, 0) });
                control.Margin = new Padding(0, 5, 0, 5);
                grid.Controls.Add(control);
            };
            add("위치", side);
            if (Screen.AllScreens.Length > 1) add("모니터", screen);
            add("판 높이 (최대)", height);
            add("글자 크기", text);
            add("배경 진하기", panel);
            add("새로 받아 오는 간격", refresh);
            autorun.Margin = new Padding(3, 8, 0, 0);
            return Page("화면", grid, autorun);
        }

        // ---------- 값 채우기와 저장 ----------

        void Fill()
        {
            calendars.Lines = Result.Calendars.ToArray();
            token.Text = Result.NotionToken;
            tasksUrl.Text = Result.TasksUrl;
            foreach (var n in Result.NotionSources) notion.Items.Add(n, true);

            Options(side, Result.Side, "오른쪽", "right", "가운데", "center", "왼쪽", "left");
            Options(height, Result.HeightPercent, "화면의 40%", 40, "화면의 60%", 60, "화면의 80%", 80, "화면 끝까지", 100);
            Options(text, Result.TextPercent, "작게", 90, "보통", 100, "크게", 115, "아주 크게", 130);
            Options(refresh, Result.RefreshMinutes, "5분", 5, "10분", 10, "30분", 30, "1시간", 60);
            var screens = new List<object> { "주 모니터", "" };
            foreach (var s in Screen.AllScreens)
            {
                screens.Add((s.Primary ? "주 모니터 고정" : "모니터") + " " + s.DeviceName.Replace(@"\\.\DISPLAY", "") + " (" + s.Bounds.Width + " x " + s.Bounds.Height + ")");
                screens.Add(s.DeviceName);
            }
            Options(screen, Result.Screen, screens.ToArray());
            panel.Value = Result.PanelPercent;
            autorun.Checked = Startup.Enabled || !Result.HasSources; // 처음 쓸 때는 켜 둔 채로 보여 준다
        }

        static void Options(ComboBox box, object current, params object[] pairs)
        {
            for (int i = 0; i < pairs.Length; i += 2)
            {
                int n = box.Items.Add(new Choice { Text = (string)pairs[i], Value = pairs[i + 1] });
                if (pairs[i + 1].Equals(current)) box.SelectedIndex = n;
            }
            if (box.SelectedIndex < 0) box.SelectedIndex = 0;
        }

        static T Picked<T>(ComboBox box) { return (T)((Choice)box.SelectedItem).Value; }

        async void Save()
        {
            try
            {
                if (token.Text.Trim() != "" && notion.CheckedItems.Count == 0)
                {
                    // 토큰만 넣고 바로 저장을 누른 경우
                    if (notion.Items.Count == 0) await LoadNotion();
                    if (IsDisposed) return;
                    if (notion.CheckedItems.Count == 0)
                    {
                        tabs.SelectedTab = notionTab;
                        if (notion.Items.Count > 0) Show(notionStatus, "보여 줄 것에 체크해 주세요. 노션을 쓰지 않으려면 토큰을 지우면 됩니다.", Bad);
                        return;
                    }
                }

                var s = Result;
                s.Calendars = Lines(calendars).Select(Sources.NormalizeCalendarUrl).Distinct().ToList();
                s.NotionToken = token.Text.Trim();
                s.NotionSources = notion.CheckedItems.Cast<NotionSource>().ToList();
                s.TasksUrl = tasksUrl.Text.Trim();
                s.Side = Picked<string>(side);
                s.Screen = Picked<string>(screen);
                s.HeightPercent = Picked<int>(height);
                s.TextPercent = Picked<int>(text);
                s.RefreshMinutes = Picked<int>(refresh);
                s.PanelPercent = panel.Value;
                Startup.Enabled = autorun.Checked;
                DialogResult = DialogResult.OK;
            }
            catch (Exception ex) { Log.Write("설정 저장 실패", ex); MessageBox.Show("저장하지 못했습니다.\n" + ex.Message, "바탕화면 할 일"); }
        }

        static List<string> Lines(TextBox box) { return box.Lines.Select(l => l.Trim()).Where(l => l != "").Distinct().ToList(); }

        // ---------- 연결 확인 ----------

        async void CheckCalendars()
        {
            var urls = Lines(calendars).Select(Sources.NormalizeCalendarUrl).ToList();
            if (urls.Count == 0) { Show(calendarStatus, "주소를 먼저 붙여 넣어 주세요.", Bad); return; }
            if (busy) return;
            busy = true;
            Show(calendarStatus, "확인하는 중…", Quiet);
            var results = new List<KeyValuePair<string, Color>>();
            for (int i = 0; i < urls.Count; i++)
            {
                string url = urls[i];
                var feed = new Feed { Name = "캘린더" };
                string error = await Try(() => Sources.FetchCalendar(feed, url, DateTime.Today, DateTime.Today.AddDays(31)));
                results.Add(error == null
                    ? new KeyValuePair<string, Color>(feed.Name + ": 앞으로 한 달 일정 " + feed.Items.Count + "개", Good)
                    : new KeyValuePair<string, Color>((i + 1) + "번째 줄: " + error, Bad));
            }
            busy = false;
            if (!IsDisposed) Show(calendarStatus, results);
        }

        async Task LoadNotion()
        {
            string t = token.Text.Trim();
            if (t == "") { Show(notionStatus, "토큰을 먼저 붙여 넣어 주세요.", Bad); return; }
            if (busy) return;
            busy = true;
            Show(notionStatus, "불러오는 중…", Quiet);
            List<NotionApi.Found> found = null;
            string error = await Try(() => found = new NotionApi(t).Find());
            busy = false;
            if (IsDisposed) return;
            if (error != null) { Show(notionStatus, error, Bad); return; }
            loaded = true;
            if (found.Count == 0) { Show(notionStatus, "토큰은 맞지만 볼 수 있는 페이지가 없습니다. 2번을 확인해 주세요.", Bad); return; }

            var keep = new HashSet<string>(notion.CheckedItems.Cast<NotionSource>().Select(n => n.Id));
            if (keep.Count == 0) keep.UnionWith(found.Where(f => f.LooksLikeTodo).Take(3).Select(f => f.Source.Id)); // 이름이 할 일 같은 것만 미리 체크
            var gone = notion.CheckedItems.Cast<NotionSource>().Where(n => found.All(f => f.Source.Id != n.Id)).ToList(); // 이번에 안 나왔어도 골라 둔 것은 남긴다
            notion.BeginUpdate();
            notion.Items.Clear();
            foreach (var n in gone) notion.Items.Add(n, true);
            foreach (var n in found.Select(f => f.Source).OrderByDescending(x => keep.Contains(x.Id))) notion.Items.Add(n, keep.Contains(n.Id));
            notion.EndUpdate();
            int pages = found.Count(f => f.Source.Page);
            Show(notionStatus, "데이터베이스 " + (found.Count - pages) + "개, 페이지 " + pages + "개를 찾았습니다. 보여 줄 것에 체크하세요.", Good);
        }

        async void CheckTasks()
        {
            string url = tasksUrl.Text.Trim();
            if (url == "") { Show(tasksStatus, "웹 앱 URL을 먼저 붙여 넣어 주세요.", Bad); return; }
            if (busy) return;
            busy = true;
            Show(tasksStatus, "확인하는 중…", Quiet);
            List<Feed> lists = null;
            string error = await Try(() => lists = Sources.FetchTaskLists(url, Result.TasksKey));
            busy = false;
            if (IsDisposed) return;
            if (error != null) Show(tasksStatus, error, Bad);
            else Show(tasksStatus, lists.Select(l => new KeyValuePair<string, Color>(l.Name + ": 할 일 " + l.Items.Count + "개", Good)));
        }

        static async Task<string> Try(Action work)
        {
            try { await Task.Run(work); return null; }
            catch (SourceException ex) { return ex.Message; }
            catch (Exception ex) { Log.Write("연결 확인 실패", ex); return "받은 내용을 읽을 수 없음"; }
        }

        // ---------- 모양 ----------

        static TabPage Page(string title, params Control[] controls)
        {
            var flow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(14, 12, 6, 6) };
            flow.Controls.AddRange(controls);
            var page = new TabPage(title) { UseVisualStyleBackColor = false, BackColor = SystemColors.Window };
            page.Controls.Add(flow);
            return page;
        }

        static Label Para(string text) { return Para(text, SystemColors.ControlText); }

        static Label Para(string text, Color color)
        {
            return new Label { Text = text, AutoSize = true, MaximumSize = new Size(ContentWidth + 10, 0), ForeColor = color, Margin = new Padding(3, 0, 3, 8) };
        }

        static FlowLayoutPanel Status() { return new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = new Padding(0, 4, 0, 6), MinimumSize = new Size(10, 17) }; }

        static void Show(FlowLayoutPanel status, string text, Color color) { Show(status, new[] { new KeyValuePair<string, Color>(text, color) }); }

        static void Show(FlowLayoutPanel status, IEnumerable<KeyValuePair<string, Color>> lines)
        {
            status.SuspendLayout();
            foreach (var old in status.Controls.Cast<Control>().ToList()) old.Dispose();
            foreach (var l in lines) status.Controls.Add(new Label { Text = l.Key, ForeColor = l.Value, AutoSize = true, MaximumSize = new Size(status.Parent.ClientSize.Width - 40, 0), Margin = new Padding(3, 0, 3, 1) });
            status.ResumeLayout(true);
        }

        static Control Space(int h) { return new Panel { Height = h, Width = 1, Margin = Padding.Empty }; }

        static TextBox Multiline(int height)
        {
            return new TextBox { Multiline = true, WordWrap = false, ScrollBars = ScrollBars.Vertical, Width = ContentWidth, Height = height, Margin = new Padding(3, 0, 3, 8) };
        }

        static Button Small(string text) { return new Button { Text = text, AutoSize = true, MinimumSize = new Size(88, 27), Margin = new Padding(2, 0, 6, 0) }; }

        static Button Link(string text, string url)
        {
            var b = Small(text);
            b.Click += delegate
            {
                try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
                catch (System.ComponentModel.Win32Exception) { MessageBox.Show("브라우저를 열지 못했습니다. 주소창에 직접 넣어 주세요.\n" + url, "바탕화면 할 일"); }
            };
            return b;
        }

        static ComboBox Combo() { return new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 240 }; }
    }
}
