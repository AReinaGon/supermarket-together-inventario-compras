using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace InventarioCompras
{
    public sealed class DismissInventoryTab : MonoBehaviour, IPointerDownHandler
    {
        public Action Dismiss;
        public void OnPointerDown(PointerEventData eventData) => Dismiss?.Invoke();
    }

    public sealed class BlackboardPanel : IDisposable
    {
        private readonly Plugin plugin;
        private readonly GameBridge bridge;
        private readonly TMP_FontAsset font;
        private readonly Transform canvas;
        private readonly Transform tabs;
        private readonly List<RectTransform> nativeButtons = new List<RectTransform>();
        private readonly List<Tuple<RectTransform, Vector2, Vector3>> originalLayout = new List<Tuple<RectTransform, Vector2, Vector3>>();
        private readonly List<DismissInventoryTab> dismissHooks = new List<DismissInventoryTab>();
        private readonly List<VisualRow> visualRows = new List<VisualRow>();
        private GameObject root;
        private GameObject tabButton;
        private GameObject modal;
        private Transform previousTab;
        private TMP_Text summary, note, pageLabel, sortLabel, filterLabel, actionExplanation, modeLabel;
        private TMP_InputField search;
        private RectTransform content;
        private ScrollRect scroll;
        private Button addButton;
        private bool buyingOnly;
        private bool showLocked;
        private int sort;
        private int page;
        private string message = "Selecciona una regla para ver el detalle y personalizarla.";
        private const int PageSize = 25;
        private readonly Color white = new Color(.93f, .96f, .91f);
        private readonly Color muted = new Color(.66f, .76f, .68f);
        private readonly Color accent = new Color(.76f, .92f, .47f);
        private readonly Color panelColor = new Color(.055f, .115f, .085f, .99f);
        private static readonly CultureInfo ES = CultureInfo.GetCultureInfo("es-ES");
        public bool Alive => root && tabButton;

        public BlackboardPanel(Plugin plugin, GameBridge bridge)
        {
            this.plugin = plugin;
            this.bridge = bridge;
            tabs = bridge.Board.tabsOBJ.transform;
            canvas = tabs.parent;
            if (!canvas || canvas.name != "Canvas_Manager") throw new InvalidOperationException("No se encontró Canvas_Manager en la pizarra.");
            var sample = canvas.GetComponentInChildren<TMP_Text>(true);
            font = sample ? sample.font : TMP_Settings.defaultFontAsset;
            if (!font) throw new InvalidOperationException("No hay una fuente disponible para la pizarra.");
            try { Build(); }
            catch { Dispose(); throw; }
        }

        private void Build()
        {
            root = new GameObject("InventarioCompras_Tab", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            var rt = (RectTransform)root.transform;
            rt.SetParent(tabs, false);
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(.5f, .5f);
            rt.anchoredPosition = Vector2.zero;
            rt.sizeDelta = new Vector2(1144, 500);
            root.GetComponent<Image>().color = panelColor;
            root.SetActive(false);
            Text(root.transform, "Title", "Inventario y compras", 14, 6, 410, 28, 24, accent);
            modeLabel = Button(root.transform, "Pedido: por umbrales", 456, 6, 390, 28, () => {
                try
                {
                    var settings = bridge.CopySettings();
                    settings.OrderMode = settings.OrderMode == OrderMode.Thresholds ? OrderMode.FillShelves : OrderMode.Thresholds;
                    bridge.SaveSettings(settings); page = 0;
                    message = settings.OrderMode == OrderMode.FillShelves ? "Propuesta para llenar todos los huecos etiquetados, descontando existencias y pedidos." : "Se compra al bajar del mínimo; se repone hasta el objetivo.";
                    Refresh();
                }
                catch (Exception ex) { message = ex.Message; Refresh(); }
            }).GetComponentInChildren<TMP_Text>();
            summary = Text(root.transform, "Summary", "", 14, 39, 1115, 25, 16, white);
            search = Input(root.transform, "Buscar producto o marca…", "", 14, 73, 258, 32, false);
            search.onValueChanged.AddListener(_ => { page = 0; Render(); });
            filterLabel = Button(root.transform, "Todos", 282, 73, 130, 32, () => { buyingOnly = !buyingOnly; page = 0; Render(); }).GetComponentInChildren<TMP_Text>();
            sortLabel = Button(root.transform, "Orden: cobertura", 422, 73, 205, 32, () => { sort = (sort + 1) % 4; page = 0; Render(); }).GetComponentInChildren<TMP_Text>();
            Button(root.transform, "Bloqueados: no", 637, 73, 180, 32, () => {
                showLocked = !showLocked; page = 0;
                root.transform.Find("Bloqueados: no").GetComponentInChildren<TMP_Text>().text = "Bloqueados: " + (showLocked ? "sí" : "no"); Render();
            });
            Button(root.transform, "Ajustes globales", 827, 73, 195, 32, ShowGlobalSettings);
            Button(root.transform, "Recalcular", 1032, 73, 94, 32, () => { bridge.Refresh(); message = "Recalculado con las existencias, llegadas pendientes y lista actual."; Refresh(); });
            var widths = new[] { 225f, 105, 70, 65, 75, 60, 80, 65, 70, 80, 135 };
            var headers = new[] { "Producto", "Estantes u/max", "Almacén", "Total u.", "Ventas/d.", "Días", "Pend./lista", "u./caja", "Pedir", "Coste", "Regla · detalle" };
            float x = 14;
            for (int i = 0; i < headers.Length; i++)
            {
                Text(root.transform, "Column" + i, headers[i], x, 117, widths[i], 25, 13, muted);
                x += widths[i];
            }
            var scrollGo = Rect(root.transform, "ProductScroll", 10, 145, 1124, 251);
            scroll = scrollGo.gameObject.AddComponent<ScrollRect>();
            scroll.horizontal = false; scroll.vertical = true; scroll.scrollSensitivity = 28;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            var viewport = Rect(scrollGo, "Viewport", 0, 0, 1104, 251);
            viewport.gameObject.AddComponent<RectMask2D>();
            content = Rect(viewport, "Content", 0, 0, 1104, 0);
            scroll.viewport = viewport; scroll.content = content;
            var scrollbarRt = Rect(scrollGo, "Scrollbar", 1110, 0, 10, 251);
            var bg = scrollbarRt.gameObject.AddComponent<Image>(); bg.color = new Color(.12f, .22f, .16f);
            var sb = scrollbarRt.gameObject.AddComponent<Scrollbar>();
            var handle = Rect(scrollbarRt, "Handle", 0, 0, 10, 25);
            var handleImage = handle.gameObject.AddComponent<Image>(); handleImage.color = muted;
            sb.handleRect = handle; sb.targetGraphic = handleImage; sb.direction = Scrollbar.Direction.BottomToTop;
            scroll.verticalScrollbar = sb;
            for (int i = 0; i < PageSize; i++) visualRows.Add(CreateRow(i, widths));
            note = Text(root.transform, "Note", "", 14, 400, 805, 43, 13, muted);
            Button(root.transform, "‹", 876, 403, 45, 28, () => { if (page > 0) { page--; scroll.verticalNormalizedPosition = 1; Render(); } });
            pageLabel = Text(root.transform, "Page", "1 / 1", 927, 404, 110, 26, 14, white);
            Button(root.transform, "›", 1045, 403, 80, 28, () => { page++; scroll.verticalNormalizedPosition = 1; Render(); });
            addButton = Button(root.transform, "Añadir propuesta al pedido", 14, 452, 365, 35, () => {
                plugin.StartCoroutine(bridge.AddSuggestion(text => { message = text; Refresh(); }));
            });
            actionExplanation = Text(root.transform, "PurchaseNote", "", 393, 449, 500, 43, 12, muted);
            actionExplanation.textWrappingMode = TextWrappingModes.Normal;
            Button(root.transform, "Ir a Productos", 917, 452, 208, 35, () => {
                Close();
                var productsTab = tabs.Find("ProductsOrder_Tab");
                foreach (Transform tab in tabs) tab.gameObject.SetActive(tab == productsTab);
            });
            var bar = canvas.Find("Buttons_Bar");
            if (!bar) throw new InvalidOperationException("No se encontró la barra de secciones de la pizarra.");
            string[] names = { "Button_ProductOrder", "Button_Supermarket", "Button_Employees", "Button_Statistics", "Button_Invoices" };
            foreach (string name in names)
            {
                var button = bar.Find(name) as RectTransform;
                if (!button) throw new InvalidOperationException("No se encontró la sección " + name);
                nativeButtons.Add(button);
                originalLayout.Add(Tuple.Create(button, button.anchoredPosition, button.localScale));
                var hook = button.gameObject.AddComponent<DismissInventoryTab>(); hook.Dismiss = Close; dismissHooks.Add(hook);
            }
            tabButton = Button(bar, "Inventario y compras", 0, 0, 180, 60, Open).gameObject;
            var tabRect = (RectTransform)tabButton.transform;
            tabRect.anchorMin = tabRect.anchorMax = tabRect.pivot = new Vector2(.5f, .5f);
            for (int i = 0; i < nativeButtons.Count; i++)
            {
                nativeButtons[i].anchoredPosition = new Vector2(-475 + i * 190, 0);
                nativeButtons[i].localScale = new Vector3(nativeButtons[i].localScale.x * 180f / 220f, nativeButtons[i].localScale.y, nativeButtons[i].localScale.z);
            }
            tabRect.anchoredPosition = new Vector2(475, 0);
            // Close button is outside the tab contents and must remain the game's own control.
            var close = bar.Find("CloseButton");
            if (close) { var hook = close.gameObject.AddComponent<DismissInventoryTab>(); hook.Dismiss = Close; dismissHooks.Add(hook); }
        }

        private void Open()
        {
            foreach (Transform tab in tabs)
                if (tab.gameObject != root && tab.gameObject.activeSelf) { previousTab = tab; break; }
            foreach (Transform tab in tabs) tab.gameObject.SetActive(tab.gameObject == root);
            root.SetActive(true);
            root.transform.SetAsLastSibling();
            bridge.Refresh(); Refresh();
        }
        private void Close()
        {
            if (!root || !root.activeSelf) return;
            root.SetActive(false);
            bool anotherTab = false;
            foreach (Transform tab in tabs) if (tab.gameObject != root && tab.gameObject.activeSelf) anotherTab = true;
            if (!anotherTab)
            {
                var restore = previousTab ? previousTab : tabs.Find("ProductsOrder_Tab");
                if (restore) restore.gameObject.SetActive(true);
            }
        }
        public void Refresh()
        {
            if (!Alive || !root.activeInHierarchy) return;
            Render();
        }

        private void Render()
        {
            if (!root || !root.activeInHierarchy) return;
            string query = search.text.Trim();
            IEnumerable<PlanRow> filtered = bridge.Rows.Where(r => (showLocked || r.Product.Unlocked) && (!buyingOnly || r.Triggered));
            if (query.Length > 0) filtered = filtered.Where(r => (r.Product.Name + " " + r.Product.Brand).IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0);
            switch (sort)
            {
                case 0: filtered = filtered.OrderBy(r => r.CommittedCoverage ?? double.MaxValue).ThenBy(r => r.Product.Name); break;
                case 1: filtered = filtered.OrderByDescending(r => r.Product.AverageSold).ThenBy(r => r.Product.Name); break;
                case 2: filtered = filtered.OrderBy(r => r.Product.Name); break;
                default: filtered = filtered.OrderByDescending(r => r.Cost).ThenBy(r => r.Product.Name); break;
            }
            var selected = filtered.ToList();
            int pages = Math.Max(1, (selected.Count + PageSize - 1) / PageSize);
            page = Math.Max(0, Math.Min(page, pages - 1));
            var visible = selected.Skip(page * PageSize).Take(PageSize).ToList();
            for (int i = 0; i < visualRows.Count; i++)
            {
                var view = visualRows[i];
                view.Root.SetActive(i < visible.Count);
                if (i >= visible.Count) continue;
                var r = visible[i]; var p = r.Product;
                view.Id = p.Id;
                view.Cells[0].text = Escape(p.Name) + (string.IsNullOrEmpty(p.Brand) ? "" : " <size=10><color=#A6BEAC>" + Escape(p.Brand) + "</color></size>");
                view.Cells[1].text = p.Shelf + "/" + p.ShelfCapacity;
                view.Cells[2].text = p.Storage.ToString();
                view.Cells[3].text = p.Stock.ToString();
                view.Cells[4].text = p.HistoryDays > 0 ? N(p.AverageSold) : "—";
                view.Cells[5].text = r.Coverage.HasValue ? N(r.Coverage.Value) : (p.HistoryDays > 0 ? "Sin venta" : "—");
                view.Cells[6].text = p.IncomingUnits + "/" + ((long)p.CartBoxes * p.UnitsPerBox);
                view.Cells[7].text = p.UnitsPerBox.ToString();
                view.Cells[8].text = r.Boxes > 0 ? r.Boxes + " cajas" : (r.Triggered ? "0*" : "—");
                view.Cells[9].text = r.Boxes > 0 ? Money(r.Cost) : "—";
                view.RuleLabel.text = !r.Tracked ? (r.Rule.Tracking == Tracking.Excluded ? "Excluido" : "Sin surtido") : bridge.Settings.OrderMode == OrderMode.FillShelves ? "Llenar · detalle" : RuleText(r.Rule);
                Color color = !p.Unlocked || !r.Tracked ? muted : r.Triggered ? accent : white;
                foreach (var label in view.Cells) label.color = color;
            }
            content.sizeDelta = new Vector2(1104, visible.Count * 34);
            int need = bridge.Rows.Count(r => r.Triggered);
            int boxes = bridge.Rows.Sum(r => r.Boxes);
            double cost = bridge.Rows.Sum(r => r.Cost);
            summary.text = Escape(bridge.StoreName) + " · Día " + bridge.Day + "  ·  " + selected.Count + " productos  ·  " + need + " bajo mínimo  ·  Propuesta: " + boxes + " cajas / " + Money(cost) + "  ·  Fondos: " + Money(bridge.Funds);
            filterLabel.text = buyingOnly ? "Bajo mínimo" : "Todos";
            sortLabel.text = new[] { "Orden: cobertura", "Orden: más vendidos", "Orden: nombre", "Orden: coste" }[sort];
            pageLabel.text = (page + 1) + " / " + pages;
            var status = ProposalStatus.From(bridge.Rows, bridge.Busy, bridge.Settings.OrderMode);
            addButton.interactable = status.CanAdd && bridge.CanManage;
            addButton.GetComponentInChildren<TMP_Text>().text = status.Button;
            actionExplanation.text = bridge.CanManage ? status.Explanation : "El anfitrión debe habilitar tu permiso de compras para modificar el pedido.";
            modeLabel.text = bridge.Settings.OrderMode == OrderMode.FillShelves ? "Pedido: llenar estantes" : "Pedido: por umbrales";
            bool sparse = bridge.Rows.Any(r => r.Product.HistoryDays > 0 && r.Product.FirstHistoryDay < bridge.Day - bridge.Settings.LookbackDays);
            note.text = (string.IsNullOrEmpty(bridge.RemoteStatus) ? message : bridge.RemoteStatus) + "\n" + (string.IsNullOrEmpty(bridge.HistoryWarning) ? "Media: últimos " + bridge.Settings.LookbackDays + " días con datos." + (sparse ? " Historial con huecos: revisa las fechas en Detalle." : "") + " Pend./lista: u. pagadas / en lista. 0*: presupuesto." : bridge.HistoryWarning);
        }

        private string RuleText(ProductRule r)
        {
            var s = bridge.Settings;
            var unit = r.UseGlobal ? s.Unit : r.Unit;
            return (r.UseGlobal ? "Global " : "") + N(r.UseGlobal ? s.Minimum : r.Minimum) + " → " + N(r.UseGlobal ? s.Target : r.Target) + " " + UnitName(unit);
        }

        private VisualRow CreateRow(int index, float[] widths)
        {
            var row = Rect(content, "Row" + index, 4, index * 34, 1098, 33);
            var bg = row.gameObject.AddComponent<Image>(); bg.color = index % 2 == 0 ? new Color(.10f, .18f, .13f, .75f) : new Color(.075f, .14f, .10f, .8f);
            bg.raycastTarget = false;
            var view = new VisualRow { Root = row.gameObject, Cells = new TMP_Text[widths.Length - 1] };
            float x = 0;
            for (int i = 0; i < widths.Length - 1; i++)
            {
                view.Cells[i] = Text(row, "Cell" + i, "", x + 3, 1, widths[i] - 6, 31, 13, white);
                x += widths[i];
            }
            view.RuleLabel = Button(row, "Regla", x + 2, 2, widths[widths.Length - 1] - 8, 29, () => ShowProduct(view.Id)).GetComponentInChildren<TMP_Text>();
            view.RuleLabel.fontSize = 12;
            return view;
        }

        private void ShowProduct(int id)
        {
            var row = bridge.Rows.FirstOrDefault(r => r.Product.Id == id);
            if (row == null) return;
            var p = row.Product;
            var copy = bridge.CopySettings();
            if (!copy.Rules.TryGetValue(id, out var rule)) { rule = new ProductRule(); copy.Rules[id] = rule; }
            var body = Modal("Detalle y regla · " + p.Name);
            Text(body, "Stock", "Estantes: " + p.Shelf + "/" + p.ShelfCapacity + " u.  ·  Faltan " + p.ShelfMissing + " para llenarlos  ·  Almacén: " + p.Storage + " u.\nTotal físico: " + p.Stock + " u.  ·  Sueltas: " + p.Loose + "  ·  Vehículos: " + p.InVehicles + "  ·  En manos: " + p.Carried + "\nPagadas por llegar: " + p.IncomingUnits + " u.  ·  En lista: " + p.CartBoxes + " cajas  ·  Caja: " + p.UnitsPerBox + " u. / " + Money(p.BoxPrice), 24, 49, 970, 62, 14, white);
            Text(body, "Demand", "Hoy: " + p.SoldToday + " u.  ·  Media: " + N(p.AverageSold) + " u./día (" + p.HistoryDays + " días, del " + p.FirstHistoryDay + " al " + p.LastHistoryDay + ")  ·  Cobertura: " + (row.Coverage.HasValue ? N(row.Coverage.Value) + " días" : "sin estimación") + "\nCompra: mínimo " + N(row.MinimumUnits) + " u. → objetivo " + N(row.TargetUnits) + " u.  ·  " + row.Reason + "\n" + (p.HistoryDays < 3 ? "Historial escaso. " : "") + (p.LastHistoryDay > 0 && p.LastHistoryDay < bridge.Day - 1 ? "Datos antiguos. " : "") + "Las roturas de stock pueden reducir la media observada.", 24, 115, 970, 56, 14, muted);
            TMP_Text trackLabel = null, useLabel = null, unitLabel = null;
            trackLabel = Button(body, "Seguimiento", 24, 181, 310, 34, () => { rule.Tracking = (Tracking)(((int)rule.Tracking + 1) % 3); trackLabel.text = "Seguimiento: " + TrackName(rule.Tracking); }).GetComponentInChildren<TMP_Text>();
            trackLabel.text = "Seguimiento: " + TrackName(rule.Tracking);
            useLabel = Button(body, "Usar regla global", 348, 181, 310, 34, () => { rule.UseGlobal = !rule.UseGlobal; useLabel.text = rule.UseGlobal ? "Usar regla global: sí" : "Usar regla global: no"; }).GetComponentInChildren<TMP_Text>();
            useLabel.text = rule.UseGlobal ? "Usar regla global: sí" : "Usar regla global: no";
            unitLabel = Button(body, UnitName(rule.Unit), 672, 181, 320, 34, () => { rule.Unit = (RuleUnit)(((int)rule.Unit + 1) % 3); unitLabel.text = "Unidad de la regla: " + UnitName(rule.Unit); }).GetComponentInChildren<TMP_Text>();
            unitLabel.text = "Unidad de la regla: " + UnitName(rule.Unit);
            Text(body, "MinLabel", "Avisar cuando quede menos de", 24, 225, 440, 26, 17, white);
            var min = Input(body, "Mínimo", N(rule.Minimum), 24, 257, 440, 37, true);
            Text(body, "TargetLabel", "Pedir hasta alcanzar", 510, 225, 480, 26, 17, white);
            var target = Input(body, "Objetivo", N(rule.Target), 510, 257, 480, 37, true);
            Text(body, "Explanation", "Días usa la media de ventas; unidades y cajas permiten fijar reservas sin historial.\nLas cajas se compran completas y se descuentan todas las existencias, llegadas pendientes y lista actual.", 24, 312, 970, 48, 15, muted);
            var error = Text(body, "Error", "", 24, 363, 680, 47, 14, accent);
            Button(body, "Guardar", 724, 382, 268, 38, () => {
                try { rule.Minimum = Parse(min.text); rule.Target = Parse(target.text); bridge.SaveSettings(copy); message = "Regla guardada para " + p.Name; CloseModal(); Refresh(); }
                catch (Exception ex) { error.text = ex.Message; }
            });
        }

        private void ShowGlobalSettings()
        {
            var s = bridge.CopySettings();
            var body = Modal("Ajustes de inventario y compras · " + bridge.StoreName);
            Text(body, "Hint", "Se aplican a esta partida. Las reglas personalizadas de cada producto se conservan.", 24, 53, 970, 27, 16, muted);
            TMP_Text unitLabel = null;
            unitLabel = Button(body, "Unidad", 24, 96, 300, 34, () => { s.Unit = (RuleUnit)(((int)s.Unit + 1) % 3); unitLabel.text = "Regla global: " + UnitName(s.Unit); }).GetComponentInChildren<TMP_Text>();
            unitLabel.text = "Regla global: " + UnitName(s.Unit);
            var min = SettingField(body, "Mínimo para avisar", N(s.Minimum), 350, 91, 300);
            var target = SettingField(body, "Objetivo al pedir", N(s.Target), 680, 91, 310);
            var lookback = SettingField(body, "Días de historial (1–30)", s.LookbackDays.ToString(), 24, 174, 300);
            var maxBoxes = SettingField(body, "Máximo de cajas por producto", s.MaxBoxesPerProduct.ToString(), 350, 174, 300);
            var reserve = SettingField(body, "Dinero que quieres conservar", N(s.CashReserve), 680, 174, 310);
            var budget = SettingField(body, "Presupuesto total del pedido (0 = sin límite)", N(s.OrderBudget), 24, 257, 626);
            Text(body, "Info", "El presupuesto incluye lo que ya está en la lista.\nSe priorizan los productos con menor cobertura.\nLa propuesta nunca compra automáticamente.", 680, 260, 310, 74, 14, muted);
            var error = Text(body, "Error", "", 24, 359, 680, 59, 14, accent);
            Button(body, "Guardar ajustes", 724, 382, 268, 38, () => {
                try
                {
                    s.Minimum = Parse(min.text); s.Target = Parse(target.text);
                    s.LookbackDays = ParseInt(lookback.text); s.MaxBoxesPerProduct = ParseInt(maxBoxes.text);
                    s.CashReserve = Parse(reserve.text); s.OrderBudget = Parse(budget.text);
                    bridge.SaveSettings(s); message = "Ajustes globales guardados."; CloseModal(); Refresh();
                }
                catch (Exception ex) { error.text = ex.Message; }
            });
        }

        private TMP_InputField SettingField(Transform parent, string label, string value, float x, float y, float width)
        {
            Text(parent, label + "Label", label, x, y, width, 25, 15, white);
            return Input(parent, label, value, x, y + 29, width, 35, true);
        }
        private Transform Modal(string title)
        {
            CloseModal();
            var shade = Rect(root.transform, "RuleModal", 0, 0, 1144, 500);
            shade.gameObject.AddComponent<Image>().color = new Color(0, 0, 0, .8f);
            modal = shade.gameObject;
            var body = Rect(shade, "Dialog", 62, 30, 1020, 440);
            body.gameObject.AddComponent<Image>().color = new Color(.085f, .16f, .11f, 1);
            Text(body, "Title", title, 24, 12, 910, 34, 23, accent);
            Button(body, "×", 946, 10, 50, 34, CloseModal);
            return body;
        }
        private void CloseModal() { if (modal) UnityEngine.Object.Destroy(modal); modal = null; }

        private RectTransform Rect(Transform parent, string name, float x, float y, float width, float height)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var r = (RectTransform)go.transform;
            r.SetParent(parent, false); r.anchorMin = r.anchorMax = r.pivot = new Vector2(0, 1);
            r.anchoredPosition = new Vector2(x, -y); r.sizeDelta = new Vector2(width, height);
            return r;
        }
        private TMP_Text Text(Transform parent, string name, string text, float x, float y, float width, float height, float size, Color color)
        {
            var r = Rect(parent, name, x, y, width, height);
            var t = r.gameObject.AddComponent<TextMeshProUGUI>(); t.font = font; t.fontSize = size; t.color = color;
            t.text = text; t.raycastTarget = false; t.alignment = TextAlignmentOptions.MidlineLeft;
            t.overflowMode = TextOverflowModes.Ellipsis; t.textWrappingMode = TextWrappingModes.NoWrap;
            return t;
        }
        private Button Button(Transform parent, string label, float x, float y, float width, float height, UnityAction click)
        {
            var r = Rect(parent, label, x, y, width, height);
            var image = r.gameObject.AddComponent<Image>(); image.color = new Color(.18f, .29f, .20f, 1);
            var b = r.gameObject.AddComponent<Button>(); b.targetGraphic = image;
            var colors = b.colors; colors.highlightedColor = new Color(.75f, .92f, .65f); colors.pressedColor = new Color(.5f, .75f, .4f); colors.disabledColor = new Color(.35f, .4f, .35f); b.colors = colors;
            b.onClick.AddListener(click);
            var t = Text(r, "Label", label, 5, 0, width - 10, height, 16, white);
            t.alignment = TextAlignmentOptions.Center; t.enableAutoSizing = true; t.fontSizeMin = 10; t.fontSizeMax = 16;
            return b;
        }
        private TMP_InputField Input(Transform parent, string placeholder, string value, float x, float y, float width, float height, bool number)
        {
            var r = Rect(parent, "Input_" + placeholder, x, y, width, height);
            var image = r.gameObject.AddComponent<Image>(); image.color = new Color(.035f, .075f, .045f, 1);
            var input = r.gameObject.AddComponent<TMP_InputField>();
            var text = (TextMeshProUGUI)Text(r, "Text", "", 9, 0, width - 18, height, 17, white);
            var hint = Text(r, "Placeholder", placeholder, 9, 0, width - 18, height, 15, muted);
            input.textViewport = r; input.textComponent = text; input.placeholder = hint; input.targetGraphic = image;
            input.lineType = TMP_InputField.LineType.SingleLine;
            input.contentType = TMP_InputField.ContentType.Standard;
            input.characterLimit = number ? 14 : 80;
            input.text = value;
            return input;
        }
        private static double Parse(string value)
        {
            if (!double.TryParse(value.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) || !Settings.Finite(number)) throw new ArgumentException("Introduce un número válido.");
            return number;
        }
        private static int ParseInt(string value)
        {
            double number = Parse(value);
            if (number != Math.Truncate(number) || number < 0 || number > int.MaxValue) throw new ArgumentException("Este ajuste requiere un número entero positivo.");
            return (int)number;
        }
        private static string N(double n) => n.ToString("0.##", ES);
        private static string Money(double n) => "$" + n.ToString("N2", ES);
        private static string UnitName(RuleUnit unit) => unit == RuleUnit.Days ? "días" : unit == RuleUnit.Units ? "unidades" : "cajas";
        private static string TrackName(Tracking tracking) => tracking == Tracking.Automatic ? "automático" : tracking == Tracking.Included ? "incluir" : "excluir";
        private static string Escape(string value) => value.Replace("<", "‹").Replace(">", "›");

        public void Dispose()
        {
            Close();
            foreach (var hook in dismissHooks) if (hook) UnityEngine.Object.Destroy(hook);
            foreach (var layout in originalLayout) if (layout.Item1) { layout.Item1.anchoredPosition = layout.Item2; layout.Item1.localScale = layout.Item3; }
            if (root) UnityEngine.Object.Destroy(root);
            if (tabButton) UnityEngine.Object.Destroy(tabButton);
        }
        private sealed class VisualRow
        {
            public GameObject Root;
            public TMP_Text[] Cells;
            public TMP_Text RuleLabel;
            public int Id;
        }
    }
}
