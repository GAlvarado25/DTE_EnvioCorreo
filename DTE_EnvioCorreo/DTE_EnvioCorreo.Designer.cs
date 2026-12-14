namespace DTE_EnvioCorreo
{
    partial class DTE_EnvioCorreo
    {
        /// <summary> 
        /// Required designer variable.
        /// </summary>
        private System.ComponentModel.IContainer components = null;

        /// <summary>
        /// Clean up any resources being used.
        /// </summary>
        /// <param name="disposing">true if managed resources should be disposed; otherwise, false.</param>
        protected override void Dispose(bool disposing)
        {
            if (disposing && (components != null))
            {
                components.Dispose();
            }
            base.Dispose(disposing);
        }

        #region Component Designer generated code

        /// <summary> 
        /// Required method for Designer support - do not modify 
        /// the contents of this method with the code editor.
        /// </summary>
        private void InitializeComponent()
        {
            this.t_tiempo = new System.Timers.Timer();
            ((System.ComponentModel.ISupportInitialize)(this.t_tiempo)).BeginInit();
            // 
            // t_tiempo
            // 
            this.t_tiempo.Enabled = true;
            this.t_tiempo.Interval = 60000D;
            this.t_tiempo.Elapsed += new System.Timers.ElapsedEventHandler(this.t_tiempo_Elapsed);
            // 
            // DTE_EnvioCorreo
            // 
            this.ServiceName = "DTE_EnvioCorreo";
            ((System.ComponentModel.ISupportInitialize)(this.t_tiempo)).EndInit();

        }

        #endregion

        private System.Timers.Timer t_tiempo;
    }
}
