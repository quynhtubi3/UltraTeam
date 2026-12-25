using System.Drawing;
using System.Threading;
using ThreeTView.SupportUI;
using System.Windows.Forms;

namespace ThreeTView.Desktop
{
    internal abstract class ViewerAccountForm : Form
    {
        protected readonly Button Confirm;
        protected ViewerAccountForm(string action, int height)
        {
            Text = action + " 3TViewer";
            Font=Kit.Font(9.5f);
            AutoScaleDimensions=new SizeF(96,96);
            AutoScaleMode=AutoScaleMode.Dpi;
            ClientSize=new Size(412,height);
            FormBorderStyle=FormBorderStyle.FixedDialog;
            StartPosition=FormStartPosition.CenterScreen;
            MaximizeBox=MinimizeBox=false;
            BackColor=Kit.Page;
            ForeColor=Kit.Ink;
            using var resource=System.Windows.Application.GetResourceStream(App.IconUri)!.Stream;
            Icon=new Icon(resource,48,48);
            if(action=="Đăng nhập")Text=action;
            else
            {
                var header=new Panel{BackColor=Color.White};
                header.SetBounds(0,0,412,85);
                header.Paint+=(_,e)=>{using var pen=new Pen(Kit.Line);e.Graphics.DrawLine(pen,0,header.Height-1,header.Width,header.Height-1);};
                var logo=new PictureBox{Image=Icon.ToBitmap(),SizeMode=PictureBoxSizeMode.Zoom};
                logo.SetBounds(24,22,40,40);
                var title=new Label{Text=Text,Font=Kit.Font(13,true),ForeColor=Kit.Ink};
                title.SetBounds(78,14,314,31);
                var subtitle=new Label{Text="Tài khoản nhân viên và quản trị viên",Font=Kit.Font(9.5f),ForeColor=Kit.Muted};
                subtitle.SetBounds(79,47,312,24);
                header.Controls.AddRange([logo,title,subtitle]);
                Controls.Add(header);
            }
            var cancel=new ViewerButton{Text="Hủy",DialogResult=DialogResult.Cancel,AutoSize=false,TabIndex=3};
            cancel.SetBounds(144,height-62,98,38);
            Confirm=new ViewerButton{Text=action,Primary=true,Glyph=action=="Đăng nhập"?"\uE72A":"\uE72B",AutoSize=false};
            Confirm.SetBounds(252,height-62,136,38);
            Controls.AddRange(new Control[] { cancel, Confirm });
            AcceptButton = Confirm;
            CancelButton = cancel;
        }

        protected Label AddLabel(string text, int top, int height)
        {
            var label = new Label { Text = text, UseMnemonic = false, AutoEllipsis = true };
            label.SetBounds(22, top, 356, height);
            Controls.Add(label);
            return label;
        }
    }

    internal sealed class ViewerLoginForm : ViewerAccountForm
    {
        public SupportSession? Session { get; private set; }

        public ViewerLoginForm() : base("Đăng nhập", 238)
        {
            AddLabel("Tên đăng nhập",18,23).Font=Kit.Font(9.75f,true);
            var code=new TextBox{MaxLength=50,Name="Code",AccessibleName="Tên đăng nhập",TabIndex=0};
            var userField=Kit.Field(code,40,"\uE77B");
            userField.SetBounds(24,42,364,40);
            userField.TabIndex=0;
            AddLabel("Mật khẩu",94,23).Font=Kit.Font(9.75f,true);
            var password=new TextBox{Name="Password",AccessibleName="Mật khẩu",TabIndex=0,UseSystemPasswordChar=true};
            var secret=Kit.Field(password,40,"\uE72E");
            secret.SetBounds(24,118,364,40);
            secret.TabIndex=1;
            Controls.AddRange([userField,secret]);
            Confirm.TabIndex = 2;
            var hint = AddLabel("", 164, 40);
            hint.Visible=false;
            var cancel=(Button)CancelButton!;
            hint.TextChanged+=(_,_)=>{
                bool show=hint.Text.Length!=0;
                int bottom=secret.Bottom+LogicalToDeviceUnits(18)+(show?hint.Height:0);
                ClientSize=new Size(ClientSize.Width,bottom+Confirm.Height+LogicalToDeviceUnits(24));
                Confirm.Top=cancel.Top=bottom;
                hint.Visible=show;
            };
            var lifetime = new CancellationTokenSource();
            hint.ForeColor = Kit.Muted;
            Shown += (_, __) => code.Focus();
            Confirm.Click += async (_, __) =>
            {
                bool missingCode = string.IsNullOrWhiteSpace(code.Text);
                if (missingCode || string.IsNullOrWhiteSpace(password.Text))
                {
                    hint.ForeColor = Kit.Red;
                    hint.Text = missingCode ? "Vui lòng nhập tài khoản!" : "Vui lòng nhập mật khẩu!";
                    (missingCode ? code : password).Focus();
                    return;
                }
                Confirm.Enabled = code.Enabled = password.Enabled = false;
                hint.ForeColor = Kit.Muted;
                hint.Text = "";
                SupportSession? attempt = null;
                var token = lifetime.Token;
                try
                {
                    attempt = new SupportSession();
                    bool success = await attempt.LoginAsync(code.Text.Trim(), password.Text, token);
                    if (token.IsCancellationRequested) return;
                    if (!success)
                    {
                        hint.Text = "Sai tên đăng nhập, mật khẩu hoặc tài khoản đã bị khóa.";
                        return;
                    }
                    Session = attempt;
                    attempt = null;
                    DialogResult = DialogResult.OK;
                }
                catch (SupportRateException)
                {
                    if (!token.IsCancellationRequested) hint.Text = "Quá nhiều lần đăng nhập. Vui lòng thử lại sau một phút.";
                }
                catch (System.Exception ex) when (ex is System.IO.IOException ||
                    ex is System.Net.WebSockets.WebSocketException || ex is System.Text.Json.JsonException ||
                    ex is System.InvalidOperationException || ex is System.OperationCanceledException ||
                    ex is System.ArgumentException || ex is System.FormatException)
                {
                    if (!token.IsCancellationRequested) hint.Text = "Chưa kết nối được dịch vụ hỗ trợ 3TViewer. Kiểm tra mạng và phiên bản máy chủ.";
                }
                finally
                {
                    attempt?.Dispose();
                    if (!token.IsCancellationRequested)
                    {
                        password.Clear();
                        hint.ForeColor = Kit.Red;
                        Confirm.Enabled = code.Enabled = password.Enabled = true;
                        password.Focus();
                    }
                }
            };
            FormClosed += (_, __) => { lifetime.Cancel(); password.Clear(); lifetime.Dispose(); };
        }
    }

    internal sealed class ViewerLogoutForm : ViewerAccountForm
    {
        public ViewerLogoutForm(string code) : base("Đăng xuất", 244)
        {
            AddLabel("Bạn muốn đăng xuất khỏi tài khoản này?", 103, 26);
            var account=AddLabel(code,132,32);
            account.Font=Kit.Font(12,true);
            account.ForeColor=Kit.Blue;
            ((ViewerButton)Confirm).Danger=true;
            Confirm.DialogResult = DialogResult.OK;
        }
    }
}
