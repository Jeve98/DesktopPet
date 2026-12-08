using System;
using System.Drawing;
using System.Windows.Forms;

namespace DesktopPet
{
    /// <summary>AI 설정 창: 공급자 / 모델 / API 키 / 페르소나 + 세션·페르소나 초기화.</summary>
    internal sealed class AiSettingsForm : Form
    {
        readonly AiStore store;
        readonly Action<AiProvider> openChat;

        ComboBox providerBox;
        TextBox modelBox, keyBox;
        TextBox personaBox;
        CheckBox showKey;
        Label keyNote;
        AiProvider current;

        public AiSettingsForm(AiStore store, Action<AiProvider> openChat)
        {
            this.store = store;
            this.openChat = openChat;
            current = store.Provider;
            Build();
            LoadProvider(current, true);
        }

        void Build()
        {
            Text = "AI 설정";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterScreen;
            MaximizeBox = false; MinimizeBox = false;
            ClientSize = new Size(440, 430);
            Font = new Font("Malgun Gothic", 9f);

            AddLabel("AI 종류", 12, 14);
            providerBox = new ComboBox();
            providerBox.DropDownStyle = ComboBoxStyle.DropDownList;
            providerBox.SetBounds(12, 34, 416, 26);
            foreach (AiProvider p in AiProviders.All) providerBox.Items.Add(AiProviders.DisplayName(p));
            providerBox.SelectedIndex = Array.IndexOf(AiProviders.All, current);
            providerBox.SelectedIndexChanged += OnProviderChanged;
            Controls.Add(providerBox);

            AddLabel("모델", 12, 68);
            modelBox = new TextBox();
            modelBox.SetBounds(12, 88, 416, 26);
            Controls.Add(modelBox);

            AddLabel("API 키", 12, 122);
            keyBox = new TextBox();
            keyBox.SetBounds(12, 142, 416, 26);
            keyBox.UseSystemPasswordChar = true;
            Controls.Add(keyBox);
            showKey = new CheckBox();
            showKey.Text = "키 보기";
            showKey.SetBounds(12, 170, 80, 22);
            showKey.CheckedChanged += delegate { keyBox.UseSystemPasswordChar = !showKey.Checked; };
            Controls.Add(showKey);
            keyNote = new Label();
            keyNote.SetBounds(100, 171, 328, 20);
            keyNote.ForeColor = Color.DimGray;
            Controls.Add(keyNote);

            AddLabel("페르소나 (캐릭터 성격·말투 — 비워도 됨)", 12, 198);
            personaBox = new TextBox();
            personaBox.Multiline = true;
            personaBox.ScrollBars = ScrollBars.Vertical;
            personaBox.SetBounds(12, 218, 416, 120);
            Controls.Add(personaBox);

            Button save = Btn("저장", 12, 350, 92);
            save.Click += delegate { Save(true); };
            Button chat = Btn("저장 후 대화 열기", 110, 350, 150);
            chat.Click += delegate { if (Save(false)) { openChat(store.Provider); Close(); } };
            Button resetSession = Btn("세션 초기화", 266, 350, 100);
            resetSession.Click += OnResetSession;
            Button clearKey = Btn("페르소나·키 지우기", 12, 388, 150);
            clearKey.Click += OnClearKeyPersona;
            Button close = Btn("닫기", 352, 388, 76);
            close.Click += delegate { Close(); };
        }

        void AddLabel(string t, int x, int y)
        {
            Label l = new Label();
            l.Text = t; l.AutoSize = true; l.SetBounds(x, y, 10, 18);
            Controls.Add(l);
        }

        Button Btn(string t, int x, int y, int w)
        {
            Button b = new Button();
            b.Text = t; b.SetBounds(x, y, w, 28);
            Controls.Add(b);
            return b;
        }

        void OnProviderChanged(object sender, EventArgs e)
        {
            // 공급자를 바꾸기 전에 지금 입력 내용을 임시 반영
            StashCurrent();
            AiProvider p = AiProviders.All[providerBox.SelectedIndex];
            LoadProvider(p, false);
        }

        void StashCurrent()
        {
            store.SetModel(current, (modelBox.Text ?? "").Trim());
            store.Persona = personaBox.Text ?? "";
            string typed = keyBox.Text ?? "";
            // 비밀번호 칸이 '저장된 키'를 그대로 두는 경우는 StashCurrent 에서 건드리지 않음(LoadProvider 가 관리)
            if (keyBox.Tag == null || (string)keyBox.Tag != "saved") store.SetKey(current, typed);
        }

        void LoadProvider(AiProvider p, bool initial)
        {
            current = p;
            modelBox.Text = store.ModelOf(p);
            if (store.HasKey(p))
            {
                bool reuse = true;
                if (!initial)
                {
                    reuse = MessageBox.Show(AiProviders.DisplayName(p) + " 에 저장된 API 키가 있어요. 재사용할까요?\n\n'아니요'를 누르면 새 키를 입력할 수 있어요.",
                        "API 키", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;
                }
                if (reuse)
                {
                    keyBox.Text = store.GetKey(p);
                    keyBox.Tag = "saved";
                    keyNote.Text = "저장된 키 사용 중 (그대로 두면 재사용)";
                }
                else
                {
                    keyBox.Text = "";
                    keyBox.Tag = null;
                    keyNote.Text = "새 키를 입력하세요.";
                }
            }
            else
            {
                keyBox.Text = "";
                keyBox.Tag = null;
                keyNote.Text = "아직 키가 없어요.";
            }
            keyBox.TextChanged -= OnKeyTyped;
            keyBox.TextChanged += OnKeyTyped;
        }

        void OnKeyTyped(object sender, EventArgs e) { keyBox.Tag = null; }   // 사용자가 직접 치면 더 이상 '저장된 키'가 아님

        bool Save(bool notify)
        {
            store.Provider = current;
            store.SetModel(current, (modelBox.Text ?? "").Trim());
            store.Persona = personaBox.Text ?? "";
            string typed = (keyBox.Text ?? "").Trim();
            if (typed.Length > 0) store.SetKey(current, typed);
            store.SaveConfig();
            store.SaveKeys();
            if (notify)
                MessageBox.Show("저장했어요." + (store.HasKey(current) ? "" : "\n(API 키가 비어 있어 대화하려면 키가 필요해요.)"),
                    "AI 설정", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return true;
        }

        void OnResetSession(object sender, EventArgs e)
        {
            if (MessageBox.Show(AiProviders.DisplayName(current) + " 의 대화 이력을 모두 지울까요?", "세션 초기화",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            store.ClearHistory(current);
            MessageBox.Show("대화 이력을 지웠어요.", "세션 초기화", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        void OnClearKeyPersona(object sender, EventArgs e)
        {
            if (MessageBox.Show(AiProviders.DisplayName(current) + " 의 API 키와 페르소나를 지울까요?\n(대화 이력은 '세션 초기화'로 따로 지워요)",
                "초기화", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            store.ClearKey(current);
            store.Persona = "";
            store.SaveKeys();
            store.SaveConfig();
            keyBox.Text = ""; keyBox.Tag = null; personaBox.Text = "";
            keyNote.Text = "아직 키가 없어요.";
        }
    }
}
