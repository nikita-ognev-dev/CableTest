using Autodesk.Revit.UI;
using System;
using System.IO;
using System.Linq;
using System.Reflection;

namespace RevitConnectionDiagnostic
{
    public class RibbonApplication : IExternalApplication
    {
        private const string TabName = "SDK";
        private const string PanelName = "ЭЛ";

        public Result OnStartup(UIControlledApplication application) {
            try { application.CreateRibbonTab(TabName); }
            catch { /* Вкладка SDK уже создана другим плагином. */ }

            RibbonPanel panel = application.GetRibbonPanels(TabName).FirstOrDefault(p => p.Name == PanelName);
            if (panel == null) panel = application.CreateRibbonPanel(TabName, PanelName);

            string assemblyPath = Assembly.GetExecutingAssembly().Location;
            var buttonData = new PushButtonData(
                "GetNetworkConnections",
                "Получение связей сети",
                assemblyPath,
                "RevitConnectionDiagnostic.CheckConduitConnections");
            buttonData.ToolTip = "Найти оборудование щитка и выгрузить физические и логические связи в JSON.";
            panel.AddItem(buttonData);
            return Result.Succeeded;
        }

        public Result OnShutdown(UIControlledApplication application) { 
            return Result.Succeeded; 
        }
    }
}
