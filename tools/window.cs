using System; using System.Drawing; using System.Windows.Forms;
static class P { [STAThread] static void Main(string[] a) {
 var f=new Form{Text=a[0],StartPosition=FormStartPosition.Manual,Location=new Point(int.Parse(a[1]),int.Parse(a[2])),Size=new Size(int.Parse(a[3]),int.Parse(a[4])),BackColor=Color.FromName(a[5]),FormBorderStyle=a[6]=="0"?FormBorderStyle.None:FormBorderStyle.Sizable};
 var t=new Timer{Interval=int.Parse(a[7])}; t.Tick+=delegate{Application.Exit();}; t.Start(); Application.Run(f);} }
