// Windows 10/11, .NET Framework. No administrative privileges required.
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
[assembly: AssemblyTitle("Z1 Survival Setup")]
[assembly: AssemblyProduct("Z1 Survival Setup")]
[assembly: AssemblyVersion("1.5.0.0")]
[assembly: AssemblyFileVersion("1.5.0.0")]

namespace Z1Delivery {
    internal static class Bootstrap {
        [STAThread]
        static int Main(string[] args){
            bool diagnostic=args.Length!=0;
            try{
                ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
                if(diagnostic){
                    if(args.Length==2&&args[0]=="--verify-latest"){
                        Console.WriteLine(Release.VerifyLatest(args[1]).GetAwaiter().GetResult());
                        return 0;
                    }
                    if(args.Length==4&&args[0]=="--fixture"){
                        VerifyFixture(args[1],args[2],args[3]);return 0;
                    }
                    if(args.Length==2&&args[0]=="--render-test"){
                        Application.EnableVisualStyles();
                        using(var window=new DownloadWindow())window.Preview(args[1]);
                        return 0;
                    }
                    return 2;
                }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new DownloadWindow());
                return 0;
            }catch(Exception e){
                if(diagnostic)Console.Error.WriteLine(e);
                else MessageBox.Show(e.Message,"Z1 Survival Setup",MessageBoxButtons.OK,MessageBoxIcon.Error);
                return 1;
            }
        }
        static void Reject(Action fn){
            try{fn();}
            catch(InvalidDataException){return;}
            throw new InvalidDataException("Invalid test input accepted.");
        }
        static void VerifyFixture(string manifest,string zip,string parent){
            byte[] raw=File.ReadAllBytes(manifest);
            var test=Release.Fixture(raw);
            Reject(delegate{Release.Read(raw);});
            byte[] changed=(byte[])raw.Clone();
            changed[32]^=1;
            Reject(delegate{Release.Fixture(changed);});
            foreach(var url in new[]{"http://github.com","https://github.com/another/releases/",
                "https://github.com.example.invalid/","https://release-assets.githubusercontent.com:444/"})
                if(Release.Allowed(new Uri(url)))throw new InvalidDataException("Unexpected redirect accepted.");
            if(!Release.Allowed(new Uri(test.DownloadUrl)))throw new InvalidDataException("Unexpected release URL.");
            var folder=Release.NewFolder(parent);
            Reject(delegate{test.Extract(manifest,folder);});
            var file=test.Extract(zip,folder);
            test.VerifyApp(file);
            using(var edit=new FileStream(file,FileMode.Open,FileAccess.ReadWrite,FileShare.None)){
                edit.Position=100;int n=edit.ReadByte();edit.Position=100;edit.WriteByte((byte)(n^1));
            }
            try{Reject(delegate{test.VerifyApp(file);});}
            finally{
                using(var edit=new FileStream(file,FileMode.Open,FileAccess.ReadWrite,FileShare.None)){
                    edit.Position=100;int n=edit.ReadByte();edit.Position=100;edit.WriteByte((byte)(n^1));
                }
            }
            test.VerifyApp(file);
            Console.WriteLine("Verified signed fixture "+test.Label+", both digests, domain isolation and invalid inputs.");
        }
    }
    internal sealed class DownloadWindow:Form {
        readonly Color gold=Color.FromArgb(247,186,105),ink=Color.FromArgb(19,28,33);
        readonly Color main=Color.FromArgb(239,242,236),muted=Color.FromArgb(176,193,193);
        readonly Button action=new Button();
        readonly Label status=new Label();
        readonly Panel track=new Panel(),fill=new Panel();
        CancellationTokenSource stop;
        bool closing;
        Font Face(float size,bool bold){
            return new Font("Segoe UI",size,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel);
        }
        public DownloadWindow(){
            SuspendLayout();AutoScaleDimensions=new SizeF(96,96);AutoScaleMode=AutoScaleMode.Dpi;
            Text="Z1 Survival Setup";Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            StartPosition=FormStartPosition.CenterScreen;FormBorderStyle=FormBorderStyle.FixedSingle;
            ClientSize=new Size(542,363);MaximizeBox=false;BackColor=ink;ForeColor=main;
            DoubleBuffered=true;
            Add(new Label(),"Z1    /    SURVIVAL                                        WINDOWS   x64",13,true,gold,28,23,488,22);
            Add(new Label(),"Install the latest launcher",30,true,main,25,52,495,46);
            Add(new Label(),"Play solo or host a private server. Setup checks the download before opening and installs the server tools for you.",15,false,main,28,110,482,53);
            Add(new Label(),"You’ll need Steam and a copy of Just Survive on your account. Game files come from your own library.",14,false,muted,28,170,482,48);
            track.SetBounds(30,231,482,5);track.BackColor=Color.FromArgb(56,72,78);
            fill.BackColor=gold;fill.SetBounds(0,0,0,5);track.Controls.Add(fill);Controls.Add(track);
            Add(status,"Ready to check for a signed release on GitHub.",13,false,muted,28,248,488,45);
            action.SetBounds(30,298,482,41);action.FlatStyle=FlatStyle.Flat;
            action.FlatAppearance.BorderSize=0;action.BackColor=gold;action.ForeColor=ink;
            action.Font=Face(15,true);action.Text="Download and continue";action.Cursor=Cursors.Hand;
            action.Click+=Go;Controls.Add(action);AcceptButton=action;
            FormClosing+=delegate(object sender,FormClosingEventArgs e){
                if(stop!=null){e.Cancel=true;closing=true;stop.Cancel();}
            };
            ResumeLayout(true);
        }
        void Add(Label label,string body,float size,bool bold,Color color,int l,int t,int w,int h){
            label.SetBounds(l,t,w,h);label.Text=body;label.Font=Face(size,bold);
            label.ForeColor=color;label.AutoEllipsis=true;label.UseMnemonic=false;Controls.Add(label);
        }
        void ShowProgress(string label,long bytes,long total){
            fill.Width=(int)((long)track.Width*bytes/total);
            status.Text=bytes>=total?"Verifying the installer and release archive…":
                String.Format("Version {0}     /     {1:0.0} of {2:0.0} MB",label,bytes/1000000d,total/1000000d);
        }
        async void Go(object sender,EventArgs e){
            if(stop!=null){action.Enabled=false;stop.Cancel();return;}
            var current=new CancellationTokenSource(TimeSpan.FromSeconds(30));
            stop=current;action.Text="Cancel";fill.Width=0;status.ForeColor=muted;
            status.Text="Checking the latest GitHub release…";
            try{
                var release=await Release.Latest(current.Token);
                if(release.Number<new Version(1,5,0,0))throw new InvalidDataException("This release is out of date.");
                current.CancelAfter(TimeSpan.FromMinutes(15));
                ShowProgress(release.Label,0,release.ArchiveSize);
                string file=await Task.Run(()=>release.Fetch(Release.Cache,delegate(long n,long total){
                    BeginInvoke((Action)delegate{if(stop==current)ShowProgress(release.Label,n,total);});
                },current.Token));
                current.Token.ThrowIfCancellationRequested();
                using(var hold=File.OpenRead(file)){
                    release.VerifyApp(file);
                    current.Token.ThrowIfCancellationRequested();
                    using(var process=Process.Start(new ProcessStartInfo(file,"--setup"){
                        WorkingDirectory=Path.GetDirectoryName(file),UseShellExecute=false
                    })){
                        if(process==null)throw new IOException("Windows could not open the signed download.");
                    }
                }
                closing=true;
            }catch(Exception ex){
                status.ForeColor=gold;fill.Width=0;
                status.Text=current.IsCancellationRequested?"Download stopped. Select Retry to start again.":
                    ex.Message+" Check your internet connection and retry.";
            }finally{
                stop=null;current.Dispose();action.Enabled=true;action.Text="Retry";
                if(closing)Close();
            }
        }
        internal void Preview(string file){
            ShowProgress("1.5.0",35800000,60000000);
            action.Text="Cancel";
            // Render child controls explicitly without ever showing a Form.
            using(var b=new Bitmap(ClientSize.Width,ClientSize.Height)){
                using(var g=Graphics.FromImage(b)){
                    g.Clear(BackColor);
                    foreach(Control control in Controls){
                        using(var child=new Bitmap(control.Width,control.Height)){
                            control.DrawToBitmap(child,new Rectangle(Point.Empty,control.Size));
                            g.DrawImageUnscaled(child,control.Left,control.Top);
                        }
                    }
                    using(var brush=new SolidBrush(gold))g.FillRectangle(brush,track.Left,track.Top,fill.Width,track.Height);
                }
                b.Save(file,System.Drawing.Imaging.ImageFormat.Png);
            }
        }
    }
}
