using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace RevitConnectionDiagnostic
{
    [Transaction(TransactionMode.Manual)]
    [Regeneration(RegenerationOption.Manual)]
    public class CheckConduitConnections : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            UIDocument uiDoc = commandData.Application.ActiveUIDocument;
            Document doc = uiDoc.Document;
            Element panel;
            try
            {
                Reference picked = uiDoc.Selection.PickObject(ObjectType.Element, "Выбери щиток для получения связей сети");
                panel = doc.GetElement(picked);
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }

            Parameter mark = panel.LookupParameter("Марка");
            if (mark == null || mark.StorageType != StorageType.String || String.IsNullOrWhiteSpace(mark.AsString()))
            {
                TaskDialog.Show("Получение связей сети", "У выбранного элемента нет заполненного текстового параметра «Марка». Выбери щиток, например ЩА1.");
                return Result.Cancelled;
            }
            string panelMark = mark.AsString().Trim();
            List<Element> all = new FilteredElementCollector(doc).WhereElementIsNotElementType().ToList();
            List<Element> assigned = all.Where(e => e.Id != panel.Id && String.Equals(ReadString(e, "Щит"), panelMark, StringComparison.OrdinalIgnoreCase)).ToList();
            List<string> warnings = all.Where(e => e.Id != panel.Id && e.LookupParameter("Щит") != null)
                .Where(e => !String.Equals(ReadString(e, "Щит"), panelMark, StringComparison.OrdinalIgnoreCase))
                .Select(e => PhysicalConnectionScanner.Describe(e) + " — не привязан к щитку " + panelMark +
                    " (параметр «Щит»: " + (String.IsNullOrWhiteSpace(ReadString(e, "Щит")) ? "пусто" : ReadString(e, "Щит")) + ")")
                .ToList();

            ConnectionScanResult scan = PhysicalConnectionScanner.Scan(assigned);
            string timestamp = DateTime.Now.ToString("dd.MM.yyyy_HH.mm", System.Globalization.CultureInfo.InvariantCulture);
            string jsonPath = Path.Combine(Path.GetTempPath(), "Revit_Connection_Check_" + timestamp + ".json");
            object json = JsonExport.Build(panel, panelMark, assigned, scan, warnings);
            var serializer = new JavaScriptSerializer { MaxJsonLength = Int32.MaxValue };
            File.WriteAllText(jsonPath, serializer.Serialize(json), new UTF8Encoding(false));

            TaskDialog dialog = new TaskDialog("Получение связей сети");
            dialog.MainInstruction = "JSON выгружен";
            dialog.MainContent = "Щиток: " + panelMark + "\nНайдено приборов в щитке: " + assigned.Count +
                "\nЭлементов в физических связях: " + scan.Visited.Count + "\nПредупреждений: " + warnings.Count +
                "\n\nJSON: " + jsonPath;
            dialog.ExpandedContent = warnings.Count == 0 ? "Все элементы с параметром «Щит» привязаны к выбранному щитку." :
                "Не привязаны к щитку «" + panelMark + "»:\n\n" + String.Join("\n", warnings);
            dialog.CommonButtons = TaskDialogCommonButtons.Ok;
            dialog.Show();
            return Result.Succeeded;
        }

        private static string ReadString(Element element, string parameterName)
        {
            Parameter p = element.LookupParameter(parameterName);
            if ((p == null || !p.HasValue) && element is FamilyInstance)
            {
                FamilySymbol symbol = ((FamilyInstance)element).Symbol;
                if (symbol != null) p = symbol.LookupParameter(parameterName);
            }
            if (p == null || !p.HasValue) return "";
            return p.StorageType == StorageType.String ? (p.AsString() ?? "").Trim() : (p.AsValueString() ?? "").Trim();
        }
    }
}
