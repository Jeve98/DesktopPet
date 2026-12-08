using System;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

namespace DesktopPet
{
    /// <summary>캐릭터 위에 뜨는 대화 창. 입력 → AI 답변(백그라운드) → 이력 표시. 답변은 말풍선으로도 전달.</summary>
    internal sealed class AiChatForm : Form
    {
        readonly AiService service;
        readonly Action<string> onReplyBubble;   // 답변을 캐릭터 말풍선으로도 보여주기
        RichTextBox view;
        TextBox input;
        Button send;
        bool busy;

        public AiChatForm(AiService service, Action<string> onReplyBubble)
        {
            this.service = service;
            this.onReplyBubble = onReplyBubble;
            Build();
            foreach (AiMessage m in service.History) Append(m.Role == "assistant" ? "펫" : "나", m.Content);
            if (service.Count == 0) AppendSystem("대화를 시작해 보세요. (" + AiProviders.DisplayName(service.Provider) + ")");
        }

        void Build()
        {
            Text = "펫과 대화 — " + AiProviders.DisplayName(service.Provider);
            StartPosition = FormStartPosition.Manual;
            FormBorderStyle = FormBorderStyle.SizableToolWindow;
            ClientSize = new Size(360, 420);
            MinimumSize = new Size(300, 300);
            TopMost = true;
            Font = new Font("Malgun Gothic", 9.5f);

            view = new RichTextBox();
            view.ReadOnly = true;
            view.BackColor = Color.White;
            view.BorderStyle = BorderStyle.None;
            view.Dock = DockStyle.Fill;
            Controls.Add(view);

            Panel bottom = new Panel();
            bottom.Dock = DockStyle.Bottom;
            bottom.Height = 76;
            Controls.Add(bottom);

            input = new TextBox();
            input.Multiline = true;
            input.ScrollBars = ScrollBars.Vertical;
            input.SetBounds(8, 8, 262, 60);
            input.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top | AnchorStyles.Bottom;
            input.KeyDown += OnInputKey;
            bottom.Controls.Add(input);

            send = new Button();
            send.Text = "보내기";
            send.SetBounds(278, 8, 74, 32);
            send.Anchor = AnchorStyles.Right | AnchorStyles.Top;
            send.Click += delegate { DoSend(); };
            bottom.Controls.Add(send);

            Button reset = new Button();
            reset.Text = "세션 초기화";
            reset.SetBounds(278, 44, 74, 24);
            reset.Anchor = AnchorStyles.Right | AnchorStyles.Bottom;
            reset.Click += OnReset;
            bottom.Controls.Add(reset);

            // 창을 처음에 위쪽에 띄운다(호출부에서 위치 조정도 함)
            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            Location = new Point(wa.Right - Width - 40, wa.Bottom - Height - 60);
        }

        /// <summary>캐릭터 위에 오도록 위치를 잡아 준다(화면 밖으로 안 나가게).</summary>
        public void PlaceAbove(int petCenterX, int petTopY)
        {
            Rectangle wa = Screen.GetWorkingArea(new Point(petCenterX, petTopY));
            int x = petCenterX - Width / 2;
            int y = petTopY - Height - 10;
            if (x < wa.Left + 4) x = wa.Left + 4;
            if (x + Width > wa.Right - 4) x = wa.Right - Width - 4;
            if (y < wa.Top + 4) y = wa.Top + 4;
            if (y + Height > wa.Bottom - 4) y = wa.Bottom - Height - 4;
            Location = new Point(x, y);
        }

        void OnInputKey(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter && !e.Shift)   // Enter 전송, Shift+Enter 줄바꿈
            {
                e.SuppressKeyPress = true;
                DoSend();
            }
        }

        void DoSend()
        {
            if (busy) return;
            string text = (input.Text ?? "").Trim();
            if (text.Length == 0) return;
            input.Text = "";
            Append("나", text);
            SetBusy(true);
            AppendSystem("…");
            Thread t = new Thread(delegate ()
            {
                string reply = null, error = null;
                try { reply = service.Send(text); }
                catch (AiException ax) { error = ax.Message; }
                catch (Exception ex) { error = ex.Message; Log.Error("AI 전송", ex); }
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        RemoveLastSystem();
                        if (error != null) AppendSystem("⚠ " + error);
                        else
                        {
                            Append("펫", reply);
                            if (onReplyBubble != null) onReplyBubble(reply);
                        }
                        SetBusy(false);
                    });
                }
                catch (Exception) { }
            });
            t.IsBackground = true;
            t.Start();
        }

        void OnReset(object sender, EventArgs e)
        {
            if (MessageBox.Show("이 대화 이력을 모두 지울까요?", "세션 초기화", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            service.ResetHistory();
            view.Clear();
            AppendSystem("대화 이력을 지웠어요.");
        }

        void SetBusy(bool b)
        {
            busy = b;
            send.Enabled = !b;
            input.Enabled = !b;
            if (!b) input.Focus();
        }

        int lastSystemStart = -1;

        void Append(string who, string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            view.SelectionStart = view.TextLength;
            view.SelectionColor = who == "나" ? Color.FromArgb(40, 90, 160) : Color.FromArgb(120, 70, 150);
            view.SelectionFont = new Font(Font, FontStyle.Bold);
            view.AppendText(who + "  ");
            view.SelectionColor = Color.FromArgb(30, 30, 40);
            view.SelectionFont = new Font(Font, FontStyle.Regular);
            view.AppendText(text + "\n\n");
            view.SelectionStart = view.TextLength;
            view.ScrollToCaret();
        }

        void AppendSystem(string text)
        {
            lastSystemStart = view.TextLength;
            view.SelectionStart = view.TextLength;
            view.SelectionColor = Color.Gray;
            view.SelectionFont = new Font(Font, FontStyle.Italic);
            view.AppendText(text + "\n");
            view.SelectionColor = Color.FromArgb(30, 30, 40);
            view.SelectionFont = new Font(Font, FontStyle.Regular);
            view.SelectionStart = view.TextLength;
            view.ScrollToCaret();
        }

        void RemoveLastSystem()
        {
            if (lastSystemStart < 0 || lastSystemStart > view.TextLength) return;
            view.SelectionStart = lastSystemStart;
            view.SelectionLength = view.TextLength - lastSystemStart;
            view.SelectedText = "";
            lastSystemStart = -1;
        }
    }
}
