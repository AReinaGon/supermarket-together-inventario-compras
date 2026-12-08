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
        private RestockDialog restockDialog;
        private Transform previousTab;
        private TMP_Text summary, note, pageLabel, sortLabel, filterLabel, actionExplanation, modeLabel, buySummary, targetSummary, budgetSummary, emptyState, tasksLabel, actionColumn;
        private TMP_InputField search;
        private RectTransform content;
        private ScrollRect scroll;
        private Button addButton;
        private InventoryView viewMode = InventoryView.ToBuy;
        private bool showLocked;
        private int sort;
        private int page;
        private string message = "Abre Qué hago ahora para reponer con mercancía que ya tienes. Las compras se confirman en Productos.";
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
            Text(root.transform, "Title", "Inventario y compras", 16, 5, 420, 32, 25, accent);
            tasksLabel = Button(root.transform, "Qué hago ahora", 440, 8, 192, 30, ShowRestockTasks).GetComponentInChildren<TMP_Text>();
            tasksLabel.fontSize = 14;
            modeLabel = Button(root.transform, "Comprar por consumo", 646, 8, 278, 30, () => {
                try
                {
                    var settings = bridge.CopySettings();
                    settings.OrderMode = settings.OrderMode == OrderMode.Thresholds ? OrderMode.FillShelves : OrderMode.Thresholds;
                    bridge.SaveSettings(settings); page = 0;
                    message = settings.OrderMode == OrderMode.FillShelves ? "Calculando lo que falta para llenar los estantes, contando también el almacén." : "Calculando el pedido con las ventas de los últimos días.";
                    Refresh();
                }
                catch (Exception ex) { message = ex.Message; Refresh(); }
            }).GetComponentInChildren<TMP_Text>();
            Button(root.transform, "Cómo funciona", 938, 8, 190, 30, ShowHelp);
            summary = Text(root.transform, "Summary", "", 16, 37, 1112, 22, 14, muted);
            buySummary = SummaryCard("Pedido sugerido", 16, 68, 356);
            targetSummary = SummaryCard("Cuándo comprar", 386, 68, 372);
            budgetSummary = SummaryCard("Disponible para comprar", 772, 68, 356);
            search = Input(root.transform, "Buscar un producto o una marca…", "", 16, 134, 310, 32, false);
            search.onValueChanged.AddListener(_ => { page = 0; Render(); });
            filterLabel = Button(root.transform, "Por comprar", 338, 134, 160, 32, () => { viewMode = (InventoryView)(((int)viewMode + 1) % 3); page = 0; scroll.verticalNormalizedPosition = 1; Render(); }).GetComponentInChildren<TMP_Text>();
            sortLabel = Button(root.transform, "Menos días primero", 510, 134, 226, 32, () => { sort = (sort + 1) % 4; page = 0; Render(); }).GetComponentInChildren<TMP_Text>();
            Button(root.transform, "Ajustar compra", 748, 134, 210, 32, ShowGlobalSettings);
            Button(root.transform, "Actualizar", 970, 134, 158, 32, () => { bridge.Refresh(true); message = "Existencias y pedido actualizados."; Refresh(); });
            var widths = new[] { 250f, 115, 100, 110, 125, 180, 125, 95 };
            var headers = new[] { "Producto", "En tienda", "Almacén", "Ventas/día", "Alcanza para", "Por llegar / lista", "Comprar", "Detalle" };
            float x = 16;
            for (int i = 0; i < headers.Length; i++)
            {
                var heading = Text(root.transform, "Column" + i, headers[i], x, 178, widths[i], 24, 14, muted);
                if (i == 6) actionColumn = heading;
                x += widths[i];
            }
            var scrollGo = Rect(root.transform, "ProductScroll", 10, 206, 1124, 192);
            scroll = scrollGo.gameObject.AddComponent<ScrollRect>();
            scroll.horizontal = false; scroll.vertical = true; scroll.scrollSensitivity = 34;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            var viewport = Rect(scrollGo, "Viewport", 0, 0, 1104, 192);
            viewport.gameObject.AddComponent<Image>().color = Color.clear;
            viewport.gameObject.AddComponent<RectMask2D>();
            content = Rect(viewport, "Content", 0, 0, 1104, 0);
            scroll.viewport = viewport; scroll.content = content;
            var scrollbarRt = Rect(scrollGo, "Scrollbar", 1110, 0, 10, 192);
            scrollbarRt.gameObject.AddComponent<Image>().color = new Color(.12f, .22f, .16f);
            var sb = scrollbarRt.gameObject.AddComponent<Scrollbar>();
            var handle = Rect(scrollbarRt, "Handle", 0, 0, 10, 25);
            var handleImage = handle.gameObject.AddComponent<Image>(); handleImage.color = muted;
            sb.handleRect = handle; sb.targetGraphic = handleImage; sb.direction = Scrollbar.Direction.BottomToTop;
            scroll.verticalScrollbar = sb;
            for (int i = 0; i < PageSize; i++) visualRows.Add(CreateRow(i, widths));
            emptyState = Text(root.transform, "EmptyState", "", 95, 250, 950, 85, 19, white);
            emptyState.alignment = TextAlignmentOptions.Center; emptyState.textWrappingMode = TextWrappingModes.Normal;
            note = Text(root.transform, "Note", "", 16, 405, 820, 40, 13, muted);
            note.textWrappingMode = TextWrappingModes.Normal;
            Button(root.transform, "‹", 866, 407, 48, 29, () => { if (page > 0) { page--; scroll.verticalNormalizedPosition = 1; Render(); } });
            pageLabel = Text(root.transform, "Page", "1 / 1", 928, 407, 105, 29, 14, white);
            Button(root.transform, "›", 1048, 407, 80, 29, () => { page++; scroll.verticalNormalizedPosition = 1; Render(); });
            addButton = Button(root.transform, "Preparar pedido", 16, 452, 365, 36, () => {
                plugin.StartCoroutine(bridge.AddSuggestion(text => { message = text; Refresh(); }));
                Refresh();
            });
            addButton.GetComponent<Image>().color = new Color(.27f, .43f, .2f);
            actionExplanation = Text(root.transform, "PurchaseNote", "", 397, 449, 485, 43, 13, muted);
            actionExplanation.textWrappingMode = TextWrappingModes.Normal;
            Button(root.transform, "Ver lista en Productos", 897, 452, 231, 36, () => {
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
            if(restockDialog!=null) RefreshRestockDialog();
        }

        private void Render()
        {
            if (!root || !root.activeInHierarchy) return;
            string query = search.text.Trim();
            var tasks = StoreTasks.Replenishment(bridge.Rows, bridge.Day);
            var tasksById = tasks.ToDictionary(task => task.Product.Id);
            var taskOrder = tasks.Select((task, index) => new { task.Product.Id, Index = index }).ToDictionary(item => item.Id, item => item.Index);
            IEnumerable<PlanRow> filtered = bridge.Rows.Where(r => (showLocked || r.Product.Unlocked) &&
                (viewMode == InventoryView.All || (viewMode == InventoryView.ToBuy ? r.Triggered : tasksById.ContainsKey(r.Product.Id))));
            if (query.Length > 0) filtered = filtered.Where(r => (r.Product.Name + " " + r.Product.Brand).IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0);
            if (viewMode == InventoryView.Restock) filtered = filtered.OrderBy(r => taskOrder[r.Product.Id]);
            else switch (sort)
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
                view.Cells[0].text = Escape(p.Name) + (string.IsNullOrEmpty(p.Brand) ? "" : " <size=11><color=#A6BEAC>" + Escape(p.Brand) + "</color></size>");
                view.Cells[1].text = p.Shelf + "/" + p.ShelfCapacity + " u.";
                view.Cells[2].text = p.Storage + " u.";
                view.Cells[3].text = p.HistoryDays > 0 ? N(p.AverageSold) + " u." : "Sin historial";
                view.Cells[4].text = InventoryPresentation.Coverage(p);
                view.Cells[5].text = InventoryPresentation.Arrival(p);
                view.Cells[6].text = viewMode == InventoryView.Restock ? "Sacar " + tasksById[p.Id].Units + " u." :
                    r.Boxes > 0 ? InventoryPresentation.Purchase(r) + " · " + Money(r.Cost) : InventoryPresentation.Purchase(r);
                view.RuleLabel.text = "Ver";
                Color color = viewMode == InventoryView.Restock ? tasksById[p.Id].Priority == RestockPriority.Empty ? new Color(1, .77f, .4f) : white :
                    !p.Unlocked || !r.Tracked ? muted : r.Triggered ? accent : white;
                foreach (var label in view.Cells) label.color = color;
            }
            content.sizeDelta = new Vector2(1104, visible.Count * 34);
            int need = bridge.Rows.Count(r => r.Triggered);
            int boxes = bridge.Rows.Sum(r => r.Boxes);
            double cost = bridge.Rows.Sum(r => r.Cost);
            summary.text = Escape(bridge.StoreName) + " · Día " + bridge.Day + " · Lista compartida · Jugadores: 6 / Almacén: 3 / Otros: 1";
            buySummary.text = boxes > 0 ? boxes + " cajas · " + Money(cost) : "No hay compra propuesta";
            targetSummary.text = InventoryPresentation.Rule(bridge.Settings);
            budgetSummary.text = Money(InventoryPresentation.Available(bridge.Settings, bridge.Funds, bridge.CartCost)) + " · lista actual: " + Money(bridge.CartCost);
            filterLabel.text = viewMode == InventoryView.ToBuy ? "Vista: por comprar" : viewMode == InventoryView.Restock ? "Vista: reponer" : "Vista: todos";
            tasksLabel.text = "Qué hago ahora · " + tasks.Count;
            actionColumn.text = viewMode == InventoryView.Restock ? "Reponer" : "Comprar";
            sortLabel.text = viewMode == InventoryView.Restock ? "Estantes vacíos primero" : new[] { "Menos días primero", "Más vendidos primero", "Por nombre", "Mayor coste primero" }[sort];
            sortLabel.GetComponentInParent<Button>().interactable = viewMode != InventoryView.Restock;
            pageLabel.text = (page + 1) + " / " + pages;
            var status = ProposalStatus.From(bridge.Rows, bridge.Busy, bridge.Settings.OrderMode);
            addButton.interactable = viewMode != InventoryView.Restock && status.CanAdd && bridge.CanManage;
            addButton.GetComponentInChildren<TMP_Text>().text = viewMode == InventoryView.Restock ? "Reposición: mercancía que ya tienes" : status.CanAdd ? "Preparar " + boxes + " cajas · " + Money(cost) : status.Button;
            actionExplanation.text = viewMode == InventoryView.Restock ? "Saca las unidades indicadas del almacén y llévalas al estante. La lista se actualiza al reponer." :
                bridge.CanManage ? (status.CanAdd ? "Se añadirán a la lista compartida. La compra se confirma después en Productos." : status.Explanation) : "Esperando conexión o permiso de compras del anfitrión.";
            modeLabel.text = bridge.Settings.OrderMode == OrderMode.FillShelves ? "Modo: llenar estantes" : "Modo: consumo de los últimos días";
            emptyState.gameObject.SetActive(visible.Count == 0);
            emptyState.text = query.Length > 0 ? "No hay productos con ese nombre.\nPrueba otra palabra o cambia a Vista: todos." : viewMode == InventoryView.Restock ?
                "No queda reposición disponible en el almacén.\nPuede que los estantes estén llenos o que falte mercancía.\nLas cajas en manos, vehículos o por llegar se consultan en Detalle." : viewMode == InventoryView.ToBuy ?
                "No hay productos pendientes en esta vista.\n" + status.Explanation + "\nUsa Vista: todos para revisar las existencias." : "Todavía no hay productos para mostrar.";
            string context = !string.IsNullOrEmpty(bridge.RemoteStatus) ? bridge.RemoteStatus : !string.IsNullOrEmpty(EmployeeCargoPersistence.Status) ? EmployeeCargoPersistence.Status : message;
            note.text = context + "\n" + (string.IsNullOrEmpty(bridge.HistoryWarning) ? "En tienda: unidades / capacidad. Pendiente: mercancía pagada. Lista: cajas aún sin comprar." : bridge.HistoryWarning);
        }

        private void ShowRestockTasks()
        {
            bridge.Refresh(true);
            Plugin.Log.LogInfo("Reposición abierta: invitado="+bridge.IsGuest+", productos recibidos="+bridge.Rows.Count);
            var body = Modal("Qué hago ahora · reposición");
            var dialog=new RestockDialog();
            dialog.Hint=Text(body, "Hint", "", 24, 53, 970, 26, 15, muted);
            dialog.Empty=Text(body,"Waiting","",24,120,970,120,19,white);
            dialog.Empty.textWrappingMode=TextWrappingModes.Normal;
            for (int i = 0; i < 6; i++)
            {
                var row=new RestockDialogRow();
                float y = 88 + i * 46;
                row.Title=Text(body,"Task"+i,"",24,y,805,23,17,white);
                row.Reason=Text(body,"Reason"+i,"",44,y+22,785,20,13,muted);
                row.Detail=Button(body,"Detalle",850,y+3,142,32,()=>ShowProduct(row.Id));
                dialog.Rows.Add(row);
            }
            Text(body, "Manual", "Elige las cajas y repón con los controles habituales. Esta lista no compra ni mueve productos.", 24, 365, 970, 22, 14, muted);
            dialog.ShowAll=Button(body, "Ver todos por reponer", 24, 397, 456, 30, () => {
                viewMode = InventoryView.Restock; page = 0; search.text = ""; scroll.verticalNormalizedPosition = 1; CloseModal(); Refresh();
            });
            Button(body, "Volver", 724, 397, 268, 30, CloseModal);
            restockDialog=dialog; RefreshRestockDialog();
        }
        private void RefreshRestockDialog()
        {
            if(restockDialog==null || !modal) return;
            bool fresh=bridge.Refresh();
            if(!fresh && bridge.IsGuest && SharedBoard.Instance) SharedBoard.Instance.RequestSnapshot();
            var tasks=fresh?StoreTasks.Replenishment(bridge.Rows,bridge.Day):new List<RestockTask>();
            restockDialog.Hint.text=fresh?"Mercancía que ya tienes: estantes vacíos primero. Se actualiza mientras reponéis.":"Esperando los datos del anfitrión…";
            restockDialog.Empty.gameObject.SetActive(!fresh || tasks.Count==0);
            restockDialog.Empty.text=!fresh?(string.IsNullOrEmpty(bridge.RemoteStatus)?"Esperando datos actuales. Esta ventana se actualizará sola al recibirlos.":bridge.RemoteStatus+"\nEsta ventana se actualizará sola al recibir datos."):
                "No hay reposición disponible en el almacén ahora.\nPuede que los estantes estén llenos o que falte mercancía.\nLas cajas en manos, vehículos o por llegar se consultan en Detalle.";
            for(int i=0;i<restockDialog.Rows.Count;i++)
            {
                var row=restockDialog.Rows[i]; bool visible=i<tasks.Count;
                row.Title.gameObject.SetActive(visible); row.Reason.gameObject.SetActive(visible); row.Detail.gameObject.SetActive(visible);
                if(!visible) continue;
                var task=tasks[i]; row.Id=task.Product.Id;
                row.Title.text=(i+1)+". "+Escape(task.Product.Name)+" · sacar hasta "+task.Units+" u.";
                row.Title.color=task.Priority==RestockPriority.Empty?new Color(1,.77f,.4f):white;
                row.Reason.text=task.Reason+" · almacén: "+task.Product.Storage+" u. · en manos: "+task.Product.Carried+" u.";
            }
            restockDialog.ShowAll.interactable=fresh;
            restockDialog.ShowAll.GetComponentInChildren<TMP_Text>().text="Ver todos por reponer ("+tasks.Count+")";
        }

        private TMP_Text SummaryCard(string label, float x, float y, float width)
        {
            var card = Rect(root.transform, label, x, y, width, 54);
            card.gameObject.AddComponent<Image>().color = new Color(.1f, .19f, .135f);
            Text(card, "Label", label.ToUpperInvariant(), 10, 4, width - 20, 17, 11, muted);
            return Text(card, "Value", "", 10, 23, width - 20, 25, 16, white);
        }

        private void ShowHelp()
        {
            var body = Modal("Comprar con menos pasos");
            var help = Text(body, "Help", "1. Qué hago ahora propone reponer estantes usando el almacén: vosotros elegís y lleváis las cajas.\n2. El botón Vista alterna Por comprar, Reponer y Todos. Reponer prioriza estantes vacíos.\n3. Ajusta la compra por consumo o capacidad. Prepara la lista y confirma en Productos.\n\nEn tienda: unidades colocadas / capacidad de los estantes etiquetados.\nAlcanza para: días con las existencias totales y las ventas de días completos.\nLas tareas estiman días solo con al menos 3 días de historial y ventas recientes.\nPendiente: unidades pagadas de camino. Lista: cajas que aún no habéis comprado.\nSin historial: usa unidades o cajas, o el modo Llenar estantes.\n\nLa lista y los ajustes se comparten. Si cambian mientras editas, vuelve a abrirlos.\nDetalle muestra las ubicaciones, tamaño de caja y regla del producto.", 24, 56, 970, 310, 17, white);
            help.textWrappingMode = TextWrappingModes.Normal;
            Button(body, showLocked ? "Ocultar productos bloqueados" : "Mostrar productos bloqueados", 24, 382, 420, 38, () => { showLocked = !showLocked; CloseModal(); Refresh(); });
            Button(body, "Entendido", 724, 382, 268, 38, CloseModal);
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
            bg.raycastTarget = true;
            var view = new VisualRow { Root = row.gameObject, Cells = new TMP_Text[widths.Length - 1] };
            float x = 0;
            for (int i = 0; i < widths.Length - 1; i++)
            {
                view.Cells[i] = Text(row, "Cell" + i, "", x + 3, 1, widths[i] - 6, 31, 14, white);
                if (i == 6) { view.Cells[i].enableAutoSizing = true; view.Cells[i].fontSizeMin = 10; view.Cells[i].fontSizeMax = 14; }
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
            var body = Modal("Existencias y compra · " + p.Name);
            Text(body, "Stock", "Estantes: " + p.Shelf + "/" + p.ShelfCapacity + " u.  ·  Faltan " + p.ShelfMissing + " para llenarlos  ·  Almacén: " + p.Storage + " u.\nTotal físico: " + p.Stock + " u.  ·  Sueltas: " + p.Loose + "  ·  Vehículos: " + p.InVehicles + "  ·  En manos: " + p.Carried + "\nPagadas por llegar: " + p.IncomingUnits + " u.  ·  En lista: " + p.CartBoxes + " cajas  ·  Caja: " + p.UnitsPerBox + " u. / " + Money(p.BoxPrice), 24, 49, 970, 62, 14, white);
            Text(body, "Demand", "Hoy: " + p.SoldToday + " u.  ·  Media: " + N(p.AverageSold) + " u./día (" + p.HistoryDays + " días, del " + p.FirstHistoryDay + " al " + p.LastHistoryDay + ")  ·  Cobertura: " + (row.Coverage.HasValue ? N(row.Coverage.Value) + " días" : "sin estimación") + "\nCompra: mínimo " + N(row.MinimumUnits) + " u. → objetivo " + N(row.TargetUnits) + " u.  ·  " + row.Reason + "\n" + (p.HistoryDays < 3 ? "Historial escaso. " : "") + (p.LastHistoryDay > 0 && p.LastHistoryDay < bridge.Day - 1 ? "Datos antiguos. " : "") + "Las roturas de stock pueden reducir la media observada.", 24, 115, 970, 56, 14, muted);
            TMP_Text trackLabel = null, useLabel = null, unitLabel = null;
            TMP_InputField min = null, target = null; Button unitButton = null; Action syncRule = null;
            if (rule.UseGlobal) { rule.Unit = copy.Unit; rule.Minimum = copy.Minimum; rule.Target = copy.Target; }
            trackLabel = Button(body, "Seguimiento", 24, 181, 310, 34, () => { rule.Tracking = (Tracking)(((int)rule.Tracking + 1) % 3); trackLabel.text = "Incluir en compras: " + TrackName(rule.Tracking); }).GetComponentInChildren<TMP_Text>();
            trackLabel.text = "Incluir en compras: " + TrackName(rule.Tracking);
            useLabel = Button(body, "Usar regla global", 348, 181, 310, 34, () => { rule.UseGlobal = !rule.UseGlobal; syncRule?.Invoke(); }).GetComponentInChildren<TMP_Text>();
            useLabel.text = rule.UseGlobal ? "Usar ajustes de la tienda" : "Personalizar este producto";
            unitButton = Button(body, UnitName(rule.Unit), 672, 181, 320, 34, () => { rule.Unit = (RuleUnit)(((int)rule.Unit + 1) % 3); unitLabel.text = "Medir en: " + UnitName(rule.Unit); });
            unitLabel = unitButton.GetComponentInChildren<TMP_Text>();
            unitLabel.text = "Medir en: " + UnitName(rule.Unit);
            Text(body, "MinLabel", "Pedir cuando quede menos de…", 24, 225, 440, 26, 17, white);
            min = Input(body, "Mínimo", N(rule.Minimum), 24, 257, 440, 37, true);
            Text(body, "TargetLabel", "Comprar hasta tener…", 510, 225, 480, 26, 17, white);
            target = Input(body, "Objetivo", N(rule.Target), 510, 257, 480, 37, true);
            syncRule = () => {
                useLabel.text = rule.UseGlobal ? "Usar ajustes de la tienda" : "Personalizar este producto";
                min.interactable = target.interactable = unitButton.interactable = !rule.UseGlobal;
                unitLabel.text = "Medir en: " + UnitName(rule.UseGlobal ? copy.Unit : rule.Unit);
                if (rule.UseGlobal) { min.text = N(copy.Minimum); target.text = N(copy.Target); unitLabel.text = "Medir en: " + UnitName(copy.Unit); }
            };
            syncRule();
            var restock = StoreTasks.For(p, bridge.Day);
            Text(body, "Explanation", (restock == null ? "" : "Reposición: puedes sacar hasta " + restock.Units + " u. del almacén sin comprar esas unidades.\n") +
                "Días usa la media de ventas; unidades y cajas fijan reservas sin historial.\nLas compras descuentan todas las existencias, llegadas pendientes y lista actual.", 24, 312, 970, 48, 14, muted);
            var error = Text(body, "Error", "", 24, 363, 680, 47, 14, accent);
            Button(body, "Guardar", 724, 382, 268, 38, () => {
                try { rule.Minimum = Parse(min.text); rule.Target = Parse(target.text); bridge.SaveSettings(copy); message = "Regla guardada para " + p.Name; CloseModal(); Refresh(); }
                catch (Exception ex) { error.text = ex.Message; }
            });
        }

        private void ShowGlobalSettings()
        {
            var s = bridge.CopySettings();
            var body = Modal("Cuándo y cuánto comprar · " + bridge.StoreName);
            Text(body, "Hint", "Se aplican a esta partida. Las reglas personalizadas de cada producto se conservan.", 24, 53, 970, 27, 16, muted);
            TMP_Text unitLabel = null;
            unitLabel = Button(body, "Unidad", 24, 96, 300, 34, () => { s.Unit = (RuleUnit)(((int)s.Unit + 1) % 3); unitLabel.text = "Regla global: " + UnitName(s.Unit); }).GetComponentInChildren<TMP_Text>();
            unitLabel.text = "Regla global: " + UnitName(s.Unit);
            var min = SettingField(body, "Pedir al bajar de…", N(s.Minimum), 350, 91, 300);
            var target = SettingField(body, "Reponer hasta…", N(s.Target), 680, 91, 310);
            var lookback = SettingField(body, "Calcular ventas con los últimos… días", s.LookbackDays.ToString(), 24, 174, 300);
            var maxBoxes = SettingField(body, "Máximo de cajas por producto", s.MaxBoxesPerProduct.ToString(), 350, 174, 300);
            var reserve = SettingField(body, "Dinero que quieres dejar sin gastar", N(s.CashReserve), 680, 174, 310);
            var budget = SettingField(body, "Tope del pedido, incluida la lista (0 = sin tope)", N(s.OrderBudget), 24, 257, 626);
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
        private void CloseModal() { restockDialog=null; if (modal) { modal.SetActive(false); UnityEngine.Object.Destroy(modal); } modal = null; }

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
        private static string TrackName(Tracking tracking) => tracking == Tracking.Automatic ? "automático" : tracking == Tracking.Included ? "sí" : "no";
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
        private sealed class RestockDialog
        {
            public TMP_Text Hint,Empty;
            public Button ShowAll;
            public readonly List<RestockDialogRow> Rows=new List<RestockDialogRow>();
        }
        private sealed class RestockDialogRow
        {
            public int Id;
            public TMP_Text Title,Reason;
            public Button Detail;
        }
    }
}
