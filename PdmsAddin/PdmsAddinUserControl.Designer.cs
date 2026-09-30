namespace PdmsAddin
{
    partial class PdmsAddinUserControl
    {
        /// <summary> 
        /// 必需的设计器变量。
        /// </summary>
        private System.ComponentModel.IContainer components = null;

        /// <summary> 
        /// 清理所有正在使用的资源。
        /// </summary>
        /// <param name="disposing">如果应释放托管资源，为 true；否则为 false。</param>
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (components != null)
                {
                    components.Dispose();
                }
                if (elementHost != null)
                {
                    elementHost.Dispose();
                }
            }
            base.Dispose(disposing);
        }

        #region 组件设计器生成的代码

        /// <summary> 
        /// 设计器支持所需的方法 - 不要修改
        /// 使用代码编辑器修改此方法的内容。
        ///
        /// 注意：这个控件现在只是一个「壳」——里面唯一的子控件是 ElementHost，
        /// 真正的界面是 WPF 的 PdmsAddin.Wpf.MyToolsView（见 Wpf\MyToolsView.xaml）。
        /// </summary>
        private void InitializeComponent()
        {
            this.elementHost = new System.Windows.Forms.Integration.ElementHost();
            this.SuspendLayout();
            // 
            // elementHost
            // 
            this.elementHost.Dock = System.Windows.Forms.DockStyle.Fill;
            this.elementHost.Location = new System.Drawing.Point(0, 0);
            this.elementHost.Name = "elementHost";
            this.elementHost.Size = new System.Drawing.Size(520, 860);
            this.elementHost.TabIndex = 0;
            // 
            // PdmsAddinUserControl
            // 
            // 只有一个 Dock=Fill 的子控件，做 WinForms 自动缩放没有意义，
            // 反而可能因为设计时字体与运行时字体不一致而把内容缩掉，所以关掉。
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.None;
            this.BackColor = System.Drawing.Color.White;
            this.Controls.Add(this.elementHost);
            this.Name = "PdmsAddinUserControl";
            this.Size = new System.Drawing.Size(520, 860);
            this.ResumeLayout(false);
        }

        #endregion

        private System.Windows.Forms.Integration.ElementHost elementHost;
    }
}
