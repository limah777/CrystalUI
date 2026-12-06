using System;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;

namespace CrystalUI
{
    internal class SettingsWindow : Window
    {
        readonly Config cfg;
        string page = "general";
        ScrollViewer scroller;
        Grid root;
        bool glass;

        public SettingsWindow(Config config)
        {
            cfg = config;
            Width = 1000;
            Height = 700;
            MinWidth = 820;
            MinHeight = 540;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            FontFamily = Theme.Font;
            FontSize = Tokens.TypeBody;
            Foreground = Theme.Text;
            UseLayoutRounding = true;
            Background = Theme.Solid(Tokens.BgBase);
            WindowChrome.SetWindowChrome(this, new WindowChrome
            {
                CaptionHeight = 44,
                ResizeBorderThickness = new Thickness(6),
                GlassFrameThickness = new Thickness(-1),
                UseAeroCaptionButtons = true, // native Windows 11 buttons (dark), drawn by DWM
                CornerRadius = new CornerRadius(0),
            });
            SourceInitialized += (s, e) => ApplyBackdrop();
            StateChanged += (s, e) =>
            {
                // a maximised custom-chrome window overhangs the screen by its resize border
                if (root != null) root.Margin = new Thickness(WindowState == WindowState.Maximized ? 7 : 0);
            };
            Build();
        }

        void ApplyBackdrop()
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero) return;
            int dark = 1;
            Native.DwmSetWindowAttribute(hwnd, 20, ref dark, 4);
            int corner = 2; // round
            Native.DwmSetWindowAttribute(hwnd, 33, ref corner, 4);
            uint border = (uint)(Tokens.BorderDefault.R | (Tokens.BorderDefault.G << 8) | (Tokens.BorderDefault.B << 16));
            Native.DwmSetWindowAttributeUInt(hwnd, 34, ref border, 4);
            glass = false;
            if (Theme.TransparencyEnabled)
            {
                int type = 3; // DWMSBT_TRANSIENTWINDOW (acrylic)
                glass = Native.DwmSetWindowAttribute(hwnd, 38, ref type, 4) == 0;
            }
            if (glass) HwndSource.FromHwnd(hwnd).CompositionTarget.BackgroundColor = Colors.Transparent;
            Background = glass ? Theme.Solid(Theme.WithA(Tokens.BgBase, Tokens.OpacityWindow)) : Theme.Solid(Tokens.BgBase);
        }

        // Frame
        public void Build()
        {
            double offset = scroller != null ? scroller.VerticalOffset : 0;

            Title = "CrystalUI — " + Lang.T("Configurações", "Settings");
            root = new Grid { Margin = new Thickness(WindowState == WindowState.Maximized ? 7 : 0) };
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(252) });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1) });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // navigation
            var navRoot = new DockPanel { Background = Theme.Solid(Theme.WithA(Tokens.BgBase, 0.35)) };
            var brand = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(22, 18, 0, 26) };
            brand.Children.Add(Brand.Symbol(28, Theme.AccentColor));
            var word = Theme.Wordmark(19);
            word.Margin = new Thickness(10, 0, 0, 1);
            brand.Children.Add(word);
            DockPanel.SetDock(brand, Dock.Top);
            navRoot.Children.Add(brand);

            var version = Theme.Label(Lang.T("Versão ", "Version ") + AppVersion, Tokens.TypeCaption - 1, Theme.Faint);
            version.Margin = new Thickness(26, 0, 0, 18);
            DockPanel.SetDock(version, Dock.Bottom);
            navRoot.Children.Add(version);

            var nav = new StackPanel { Margin = new Thickness(12, 0, 12, 0) };
            NavItem(nav, "general", "", Lang.T("Geral", "General"));
            NavItem(nav, "look", "", Lang.T("Aparência", "Appearance"));
            NavItem(nav, "behavior", "", Lang.T("Comportamento", "Behavior"));
            NavItem(nav, "system", "\uE770", "Windows");
            NavItem(nav, "shortcuts", "", Lang.T("Atalhos", "Shortcuts"));
            NavItem(nav, "integrations", "", Lang.T("Integrações", "Integrations"));
            NavItem(nav, "advanced", "", Lang.T("Avançado", "Advanced"));
            NavItem(nav, "about", "", Lang.T("Sobre", "About"));
            navRoot.Children.Add(nav);
            root.Children.Add(navRoot);

            var divider = new Border { Background = Theme.Separator };
            Grid.SetColumn(divider, 1);
            root.Children.Add(divider);

            // content: caption buttons + page
            var content = new DockPanel();
            var caption = new Border { Height = 40 }; // room for the native caption buttons
            DockPanel.SetDock(caption, Dock.Top);
            content.Children.Add(caption);

            var body = new StackPanel { Margin = new Thickness(40, 0, 40, 40), MaxWidth = 780, HorizontalAlignment = HorizontalAlignment.Stretch };
            switch (page)
            {
                case "look": PageLook(body); break;
                case "behavior": PageBehavior(body); break;
                case "shortcuts": PageShortcuts(body); break;
                case "system": PageSystem(body); break;
                case "integrations": PageIntegrations(body); break;
                case "advanced": PageAdvanced(body); break;
                case "about": PageAbout(body); break;
                default: PageGeneral(body); break;
            }
            scroller = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, PanningMode = PanningMode.VerticalOnly, Focusable = false };
            content.Children.Add(scroller);
            Grid.SetColumn(content, 2);
            root.Children.Add(content);

            Content = root;
            scroller.ScrollToVerticalOffset(offset);
        }

        // Deep links: CrystalUI.exe --settings <page>  (ids or Portuguese names)
        static readonly string[] Pages = { "general", "look", "behavior", "shortcuts", "integrations", "advanced", "about", "system" };
        static readonly string[] PageNames = { "geral", "aparencia", "comportamento", "atalhos", "integracoes", "avancado", "sobre", "windows" };

        public static int PageIndex(string name)
        {
            name = (name ?? "").ToLowerInvariant();
            for (int i = 0; i < Pages.Length; i++) if (Pages[i] == name || PageNames[i] == name) return i + 1;
            return 0;
        }

        public static string PageAt(int index) { return index >= 1 && index <= Pages.Length ? Pages[index - 1] : null; }

        public void ShowPage(string id)
        {
            if (page == id) return;
            page = id;
            scroller = null;
            Build();
        }

        static string AppVersion
        {
            get { var v = typeof(SettingsWindow).Assembly.GetName().Version; return v.Major + "." + v.Minor + "." + v.Build; }
        }

        void NavItem(Panel nav, string id, string glyph, string text)
        {
            bool sel = page == id;
            var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
            sp.Children.Add(Theme.Glyph(glyph, 16, sel ? Theme.Accent : Theme.Muted));
            var label = Theme.Label(text, 14, sel ? Theme.Text : Theme.Muted, sel);
            label.Margin = new Thickness(14, 0, 0, 1);
            sp.Children.Add(label);
            var b = new Border
            {
                Height = 40,
                CornerRadius = new CornerRadius(Tokens.RadiusControl),
                BorderThickness = new Thickness(Tokens.BorderWidth),
                BorderBrush = sel ? Theme.Solid(Theme.WithA(Theme.AccentColor, 0.55)) : Brushes.Transparent,
                Background = sel ? Theme.Solid(Theme.WithA(Theme.AccentColor, 0.07)) : Brushes.Transparent,
                Margin = new Thickness(0, 0, 0, 4),
                Child = sp,
                Cursor = Cursors.Hand,
            };
            Action go = () => { if (page == id) return; page = id; scroller = null; Build(); };
            if (!sel)
            {
                b.MouseEnter += (s, e) => { b.Background = Theme.RowHover; label.Foreground = Theme.Text; };
                b.MouseLeave += (s, e) => { b.Background = Brushes.Transparent; label.Foreground = Theme.Muted; };
            }
            b.MouseLeftButtonUp += (s, e) => { e.Handled = true; go(); };
            Theme.Keyboard(b, go);
            nav.Children.Add(b);
        }

        void Changed(bool rebuild = false)
        {
            App.ConfigChanged();
            if (rebuild) Build();
        }

        // Building blocks
        static void Header(Panel p, string title, string subtitle)
        {
            var t = Theme.Heading(title, Tokens.TypeTitle, true);
            t.Margin = new Thickness(0, 4, 0, 6);
            p.Children.Add(t);
            var s = Theme.Label(subtitle, Tokens.TypeBody, Theme.Muted);
            s.Margin = new Thickness(0, 0, 0, Tokens.SpaceSection);
            p.Children.Add(s);
        }

        static StackPanel Group(Panel p, string title = null)
        {
            if (title != null)
            {
                var t = Theme.Heading(title, Tokens.TypeSection, false);
                t.Margin = new Thickness(0, p.Children.Count > 2 ? Tokens.SpaceSection + 4 : 0, 0, Tokens.SpaceItem);
                p.Children.Add(t);
            }
            var rows = new StackPanel();
            p.Children.Add(new Border
            {
                Background = Theme.Panel,
                BorderBrush = Theme.Separator,
                BorderThickness = new Thickness(Tokens.BorderWidth),
                CornerRadius = new CornerRadius(Tokens.RadiusMenu),
                Child = rows,
                Margin = new Thickness(0, 0, 0, Tokens.Space),
            });
            return rows;
        }

        static FrameworkElement Row(StackPanel group, string title, string desc, UIElement control, bool enabled = true)
        {
            if (group.Children.Count > 0)
                group.Children.Add(new Border { Height = 1, Background = Theme.Separator, Margin = new Thickness(18, 0, 18, 0) });
            var grid = new Grid { Margin = new Thickness(18, 13, 18, 13), MinHeight = 40 };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 24, 0) };
            text.Children.Add(Theme.Label(title, Tokens.TypeBody));
            if (!string.IsNullOrEmpty(desc))
            {
                var d = Theme.Label(desc, Tokens.TypeCaption, Theme.Muted);
                d.Margin = new Thickness(0, 2, 0, 0);
                d.LineHeight = Tokens.TypeCaption * 1.5;
                text.Children.Add(d);
            }
            grid.Children.Add(text);
            if (control != null)
            {
                var fe = control as FrameworkElement;
                if (fe != null) fe.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(control, 1);
                grid.Children.Add(control);
                control.IsEnabled = enabled;
            }
            if (!enabled) grid.Opacity = 0.45;
            group.Children.Add(grid);
            return grid;
        }

        void Toggle(StackPanel group, string title, string desc, bool value, Action<bool> set, bool rebuild = false, bool enabled = true)
        {
            var t = new ToggleSwitch(value);
            t.Changed += v => { set(v); Changed(rebuild); };
            Row(group, title, desc, t, enabled);
        }

        void Choice(StackPanel group, string title, string desc, string value, Action<string> set, bool rebuild, params string[] pairs)
        {
            var seg = new Segmented(value, pairs);
            seg.Changed += v => { set(v); Changed(rebuild); };
            Row(group, title, desc, seg);
        }

        void SliderRow(StackPanel group, string title, string desc, int min, int max, int value, string format, Action<int> set)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            var slider = new SimpleSlider(220) { Value = (value - min) / (double)(max - min), Step = 1.0 / (max - min) };
            var label = new TextBlock
            {
                Text = string.Format(format, value),
                Width = 64,
                TextAlignment = TextAlignment.Right,
                FontSize = Tokens.TypeBody,
                Foreground = Theme.Text,
                VerticalAlignment = VerticalAlignment.Center,
            };
            slider.ValueChanged += v =>
            {
                int n = (int)Math.Round(min + v * (max - min));
                label.Text = string.Format(format, n);
                set(n);
                Changed();
            };
            sp.Children.Add(slider);
            sp.Children.Add(label);
            Row(group, title, desc, sp);
        }

        static UIElement Keys(params string[] keys)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            for (int i = 0; i < keys.Length; i++)
            {
                if (i > 0) sp.Children.Add(new TextBlock { Text = "+", Foreground = Theme.Faint, FontSize = Tokens.TypeCaption, Margin = new Thickness(6, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center });
                sp.Children.Add(new Border
                {
                    Background = Theme.Solid(Tokens.BgRaised),
                    BorderBrush = Theme.Solid(Tokens.BorderActive),
                    BorderThickness = new Thickness(1, 1, 1, 2),
                    CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(9, 3, 9, 4),
                    MinWidth = 30,
                    Child = new TextBlock { Text = keys[i], FontSize = Tokens.TypeCaption, FontWeight = FontWeights.SemiBold, Foreground = Theme.Text, TextAlignment = TextAlignment.Center },
                });
            }
            return sp;
        }

        static UIElement Hint(string text)
        {
            return new TextBlock { Text = text, FontSize = Tokens.TypeCaption, Foreground = Theme.Muted, VerticalAlignment = VerticalAlignment.Center };
        }

        // Pages
        void PageGeneral(Panel p)
        {
            Header(p, Lang.T("Geral", "General"), Lang.T("Como o CrystalUI começa e onde a barra fica.", "How CrystalUI starts and where the bar sits."));

            var lg = Group(p, Lang.T("Idioma", "Language"));
            Choice(lg, Lang.T("Idioma do CrystalUI", "CrystalUI language"), Lang.T("Automático segue o idioma do Windows.", "Automatic follows the Windows display language."),
                   cfg.Language, v => cfg.Language = v, true, "auto", Lang.T("Automático", "Automatic"), "en", "English", "pt", "Português");

            var g = Group(p, Lang.T("Inicialização", "Startup"));
            var startup = new ToggleSwitch(App.StartsWithWindows);
            startup.Changed += v => App.StartsWithWindows = v;
            Row(g, Lang.T("Iniciar com o Windows", "Start with Windows"), Lang.T("Abre a barra automaticamente quando você entra no Windows.", "Opens the bar automatically when you sign in."), startup);
            var hideTb = new ToggleSwitch(cfg.HideTaskbar);
            hideTb.Changed += v => App.SetHideTaskbar(v);
            Row(g, Lang.T("Ocultar a barra do Windows", "Hide the Windows taskbar"), Lang.T("A barra original volta sempre que o CrystalUI fecha.", "The original taskbar comes back whenever CrystalUI closes."), hideTb);

            g = Group(p, Lang.T("Posição e tamanho", "Position and size"));
            Choice(g, Lang.T("Posição", "Position"), Lang.T("Borda da tela onde a barra flutua.", "The screen edge the bar floats on."), cfg.Position, v => cfg.Position = v, false, "bottom", Lang.T("Embaixo", "Bottom"), "top", Lang.T("Em cima", "Top"));
            bool dock = cfg.Style == "dock";
            if (!dock)
            {
                Choice(g, Lang.T("Largura", "Width"), Lang.T("Flutuante acompanha os ícones; tela inteira ocupa a largura do monitor.", "Floating fits the icons; full width spans the whole monitor."), cfg.FullWidth ? "full" : "float",
                       v => cfg.FullWidth = v == "full", true, "float", Lang.T("Flutuante", "Floating"), "full", Lang.T("Tela inteira", "Full width"));
                if (cfg.FullWidth)
                    Choice(g, Lang.T("Alinhamento dos apps", "App alignment"), null, cfg.AppsAlign, v => cfg.AppsAlign = v, false, "center", Lang.T("Centro", "Center"), "left", Lang.T("Esquerda", "Left"));
            }
            SliderRow(g, Lang.T("Tamanho dos ícones", "Icon size"), Lang.T("A altura da barra acompanha.", "The bar height follows."), dock ? 32 : 20, dock ? 72 : 40, cfg.IconSize, "{0} px", v => cfg.IconSize = v);
            SliderRow(g, Lang.T("Distância da borda", "Distance from the edge"), Lang.T("Espaço entre a barra e a borda da tela.", "Gap between the bar and the screen edge."), 0, 32, cfg.EdgeGap, "{0} px", v => cfg.EdgeGap = v);
        }

        void PageLook(Panel p)
        {
            Header(p, Lang.T("Aparência", "Appearance"), Lang.T("Personalize o visual da barra.", "Make the bar look the way you like."));

            bool dock = cfg.Style == "dock";
            var g = Group(p, Lang.T("Estilo", "Style"));
            Choice(g, Lang.T("Formato", "Shape"), dock ? Lang.T("Dock no estilo macOS: ícones grandes que crescem sob o cursor, nome do app ao passar o mouse.", "macOS-style dock: big icons that grow under the cursor, app name on hover.")
                                       : Lang.T("Barra compacta, com o desfoque do Windows atrás do vidro.", "Compact bar, with the Windows blur behind the glass."),
                   cfg.Style, v =>
                   {
                       cfg.Style = v;
                       // each style starts from its own proportions
                       cfg.IconSize = v == "dock" ? 44 : 24;
                       cfg.CornerRadius = v == "dock" ? 20 : 16;
                       cfg.Indicator = v == "dock" ? "dot" : "line";
                       if (v == "dock") cfg.FullWidth = false;
                   }, true, "dock", "Dock (macOS)", "bar", Lang.T("Barra compacta", "Compact bar"));
            if (dock)
                SliderRow(g, Lang.T("Ampliação", "Magnification"), Lang.T("Quanto os ícones crescem sob o cursor. 0 desliga.", "How much icons grow under the cursor. 0 turns it off."), 0, 100, cfg.Magnify, "{0}%", v => cfg.Magnify = v);

            g = Group(p, Lang.T("Vidro", "Glass"));
            SliderRow(g, Lang.T("Transparência", "Opacity"), Lang.T("Define a opacidade do vidro.", "How see-through the glass is.") + (dock ? Lang.T(" Padrão: 70%.", " Default: 70%.") : Lang.T(" Padrão: 60%.", " Default: 60%.")), 30, 100, cfg.Opacity, "{0}%", v => cfg.Opacity = v);
            if (!dock)
                Choice(g, Lang.T("Desfoque de fundo", "Background blur"), Lang.T("Suaviza o que fica atrás da barra.", "Softens whatever is behind the bar."), cfg.Blur, v => cfg.Blur = v, true,
                       "none", Lang.T("Nenhum", "None"), "soft", Lang.T("Leve", "Light"), "strong", Lang.T("Acrílico", "Acrylic"));
            SliderRow(g, Lang.T("Raio de canto", "Corner radius"), dock ? Lang.T("Arredondamento do dock. Padrão: 20 px.", "Dock roundness. Default: 20 px.")
                          : cfg.Blur == "none" || !Theme.TransparencyEnabled
                          ? Lang.T("Arredondamento da barra. Padrão: 16 px.", "Bar roundness. Default: 16 px.")
                          : Lang.T("Com desfoque, o Windows arredonda até 8 px. Sem desfoque, vale o raio escolhido.", "With blur on, Windows rounds up to 8 px. Without it, your radius is used."),
                      0, 32, cfg.CornerRadius, "{0} px", v => cfg.CornerRadius = v);
            Toggle(g, Lang.T("Contorno", "Outline"), Lang.T("Borda fina de 1 px, com a aresta de luz no topo.", "A thin 1 px border with a light edge on top."), cfg.ShowBorder, v => cfg.ShowBorder = v);
            if (!Theme.TransparencyEnabled)
                Row(g, Lang.T("Efeitos de transparência desligados", "Transparency effects are off"), Lang.T("O Windows está com a transparência desativada; a barra usa fundo sólido.", "Transparency is turned off in Windows, so the bar uses a solid background."),
                    new TextButton(Lang.T("Abrir", "Open"), () => Shell.Run("ms-settings:colors"), ""));

            g = Group(p, Lang.T("Cor", "Color"));
            var accent = new AccentPicker(cfg.Accent);
            accent.Changed += v => { cfg.Accent = v; Changed(true); };
            Row(g, Lang.T("Cor de destaque", "Accent color"), Lang.T("Usada em seleções e indicadores. Uma por vez.", "Used for selections and indicators."), accent);
            Choice(g, Lang.T("Indicador de app aberto", "Running app indicator"), Lang.T("Marca embaixo dos apps em execução.", "Mark under apps that are running."), cfg.Indicator, v => cfg.Indicator = v, false,
                   "line", Lang.T("Linha", "Line"), "dot", Lang.T("Ponto", "Dot"), "none", Lang.T("Nenhum", "None"));

            g = Group(p, Lang.T("Elementos da barra", "Bar items"));
            Toggle(g, Lang.T("Mostrar relógio", "Show clock"), Lang.T("Exibe o horário na barra. Clique para o calendário.", "Time on the bar. Click it for the calendar."), cfg.ShowClock, v => cfg.ShowClock = v, true);
            Toggle(g, Lang.T("Mostrar data", "Show date"), Lang.T("Linha da data embaixo da hora.", "Date line under the time."), cfg.ShowDate, v => cfg.ShowDate = v, false, cfg.ShowClock);
            Toggle(g, Lang.T("Mostrar o controle de volume", "Show volume"), Lang.T("Clique para o controle; role a roda do mouse para ajustar.", "Click for the slider, or scroll the wheel to adjust."), cfg.ShowVolume, v => cfg.ShowVolume = v);
            Toggle(g, Lang.T("Mostrar rede", "Show network"), Lang.T("Abre as Configurações Rápidas do Windows.", "Opens Windows Quick Settings."), cfg.ShowNetwork, v => cfg.ShowNetwork = v);
            Toggle(g, Lang.T("Mostrar bateria", "Show battery"), Lang.T("Só aparece em notebooks.", "Only shows up on laptops."), cfg.ShowBattery, v => cfg.ShowBattery = v);
            Toggle(g, Lang.T("Mostrar pesquisa", "Show search"), Lang.T("Botão de pesquisa do Windows.", "The Windows search button."), cfg.ShowSearch, v => cfg.ShowSearch = v);
            Toggle(g, Lang.T("Mostrar apps em segundo plano", "Show background apps"), Lang.T("Seta com os apps que estão na bandeja.", "Arrow with the apps sitting in the tray."), cfg.ShowTray, v => cfg.ShowTray = v);
            Toggle(g, Lang.T("Música tocando", "Now playing"), Lang.T("Spotify, navegador ou qualquer player. Clique para tocar/pausar.", "Spotify, your browser or any player. Click to play/pause."), cfg.ChipMedia, v => cfg.ChipMedia = v, true);
            Toggle(g, Lang.T("Uso do processador", "Processor usage"), Lang.T("Porcentagem da CPU, atualizada a cada 2 segundos.", "CPU percentage, every 2 seconds."), cfg.ChipCpu, v => cfg.ChipCpu = v, true);
            Choice(g, Lang.T("Limite do plano de IA", "AI plan limit"),
                Lang.T("Mostra quanto do limite você já usou. O login é feito no próprio site e nada fica salvo: ao fechar o CrystalUI, sai da conta.",
                    "Shows how much of your limit is used. You sign in on the site itself and nothing is saved: quitting CrystalUI signs you out."),
                cfg.AiUsage, v => cfg.AiUsage = v, true, "off", Lang.T("Desligado", "Off"), "claude", "Claude", "chatgpt", "ChatGPT");
        }

        void PageBehavior(Panel p)
        {
            Header(p, Lang.T("Comportamento", "Behavior"), Lang.T("Quando a barra aparece e como ela reage.", "When the bar shows up and how it reacts."));

            var g = Group(p, Lang.T("Visibilidade", "Visibility"));
            Choice(g, Lang.T("Ocultar automaticamente", "Auto-hide"), Lang.T("A barra some e volta ao encostar o mouse na borda.", "The bar slides away and comes back when the mouse touches the edge."), cfg.AutoHide, v => cfg.AutoHide = v, true,
                   "never", Lang.T("Nunca", "Never"), "maximized", Lang.T("Com janela maximizada", "When maximized"), "always", Lang.T("Sempre", "Always"));
            bool canReserve = cfg.AutoHide == "never";
            Toggle(g, Lang.T("Reservar espaço", "Reserve space"), canReserve ? Lang.T("Janelas maximizadas param acima da barra, em vez de passar por baixo.", "Maximized windows stop above the bar instead of going under it.")
                                                   : Lang.T("Indisponível com a ocultação automática ligada.", "Not available while auto-hide is on."),
                   cfg.ReserveSpace, v => cfg.ReserveSpace = v, false, canReserve);

            g = Group(p, Lang.T("Menu Iniciar", "Start menu"));
            Toggle(g, Lang.T("Usar o menu Iniciar do CrystalUI", "Use the CrystalUI Start menu"), Lang.T("O botão da barra abre o menu no estilo do CrystalUI, em vez do Iniciar do Windows.", "The start button opens the CrystalUI menu instead of the Windows one."),
                   cfg.CustomStart, v => cfg.CustomStart = v, true);
            Toggle(g, Lang.T("Tecla Windows abre o menu do CrystalUI", "Windows key opens the CrystalUI menu"), Lang.T("Atalhos como Win+E e Win+L continuam iguais. O Iniciar original fica no botão de energia do menu.", "Shortcuts like Win+E and Win+L still work. The original Start lives under the power button."),
                   cfg.WinKeyStart, v => cfg.WinKeyStart = v, false, cfg.CustomStart);

            g = Group(p, Lang.T("Movimento", "Motion"));
            Toggle(g, Lang.T("Animações", "Animations"), Lang.T("Transições suaves em menus, indicadores e ocultação.", "Smooth transitions in menus, indicators and auto-hide."), cfg.Animations, v => cfg.Animations = v, true);
            if (cfg.Style != "dock")
                Toggle(g, Lang.T("Ampliar ícone ao passar o mouse", "Grow icon on hover"), Lang.T("O ícone cresce levemente sob o cursor.", "The icon grows a little under the cursor."), cfg.HoverZoom, v => cfg.HoverZoom = v, false, cfg.Animations);
            Toggle(g, Lang.T("Animação ao abrir um app", "Bounce when opening an app"), Lang.T("O ícone sobe e desce uma vez enquanto o app carrega.", "The icon hops once while the app loads."), cfg.BounceOnLaunch, v => cfg.BounceOnLaunch = v, false, cfg.Animations);
        }

        void PageShortcuts(Panel p)
        {
            Header(p, Lang.T("Atalhos", "Shortcuts"), Lang.T("Teclas e gestos que a barra entende.", "Keys and gestures the bar understands."));

            var g = Group(p, Lang.T("Teclado", "Keyboard"));
            Row(g, Lang.T("Devolver a barra do Windows e sair", "Bring back the Windows taskbar and quit"), Lang.T("Funciona a qualquer momento, mesmo se algo der errado.", "Works at any time, even if something goes wrong."), Keys("Ctrl", "Alt", "Shift", "R"));
            Row(g, Lang.T("Abrir estas configurações", "Open these settings"), Lang.T("Execute o CrystalUI.exe de novo com a barra aberta.", "Run CrystalUI.exe again while the bar is open."), Hint("CrystalUI.exe"));

            g = Group(p, "Mouse");
            Row(g, Lang.T("Nova janela de um app", "New window of an app"), null, Hint(Lang.T("Clique do meio no ícone", "Middle-click the icon")));
            Row(g, Lang.T("Menu do app", "App menu"), Lang.T("Fixar, desafixar, executar como administrador, fechar.", "Pin, unpin, run as administrator, close."), Hint(Lang.T("Clique direito no ícone", "Right-click the icon")));
            Row(g, Lang.T("Reordenar apps fixados", "Reorder pinned apps"), null, Hint(Lang.T("Arrastar o ícone", "Drag the icon")));
            Row(g, Lang.T("Ajustar o volume", "Change the volume"), null, Hint(Lang.T("Roda do mouse no volume", "Scroll over the volume")));
            Row(g, Lang.T("Silenciar", "Mute"), null, Hint(Lang.T("Clique do meio no volume", "Middle-click the volume")));
            Row(g, Lang.T("Menu avançado do Windows", "Windows power user menu"), null, Hint(Lang.T("Clique direito no logo", "Right-click the logo")));
            Row(g, Lang.T("Calendário e notificações", "Calendar and notifications"), null, Hint(Lang.T("Clique no relógio", "Click the clock")));
            Row(g, Lang.T("Menu do CrystalUI", "CrystalUI menu"), null, Hint(Lang.T("Clique direito na barra", "Right-click the bar")));
        }

        void PageSystem(Panel p)
        {
            Header(p, "Windows", Lang.T("O que o CrystalUI redesenha além da barra. Tudo volta ao normal quando você desliga a opção ou fecha o app.",
                "What CrystalUI restyles beyond the bar. Everything goes back to normal when you turn an option off or quit."));

            var g = Group(p, "Alt+Tab");
            Toggle(g, Lang.T("Alt+Tab do CrystalUI", "CrystalUI Alt+Tab"),
                Lang.T("Troca o seletor de janelas por um de vidro, com prévia ao vivo de cada janela. Shift volta, Esc cancela.",
                    "Swaps the window switcher for a glass one with a live preview of each window. Shift goes back, Esc cancels."),
                cfg.AltTab, v => cfg.AltTab = v);

            g = Group(p, Lang.T("Volume e brilho", "Volume and brightness"));
            Toggle(g, Lang.T("Aviso de volume e brilho", "Volume and brightness pop-up"),
                Lang.T("As teclas de volume mostram um aviso de vidro no lugar do Windows. O brilho aparece quando a tela avisa que mudou.",
                    "The volume keys show a glass pop-up instead of the Windows one. Brightness shows when the screen reports a change."),
                cfg.VolumeOsd, v => cfg.VolumeOsd = v);

            g = Group(p, Lang.T("Widgets na área de trabalho", "Desktop widgets"));
            Toggle(g, Lang.T("Mostrar widgets", "Show widgets"),
                Lang.T("Cartões de vidro sobre o papel de parede, sempre atrás das janelas.", "Glass cards on the wallpaper, always behind your windows."),
                cfg.Widgets, v => cfg.Widgets = v, true);
            if (!cfg.Widgets) return;
            Choice(g, Lang.T("Lado da tela", "Side of the screen"), null, cfg.WidgetSide, v => cfg.WidgetSide = v, false,
                "left", Lang.T("Esquerda", "Left"), "right", Lang.T("Direita", "Right"));
            Toggle(g, Lang.T("Relógio", "Clock"), null, cfg.WidgetClock, v => cfg.WidgetClock = v);
            Toggle(g, Lang.T("Tocando agora", "Now playing"),
                Lang.T("A música ou o vídeo que aparece nos controles de mídia do Windows.", "The music or video shown in the Windows media controls."),
                cfg.WidgetMedia, v => cfg.WidgetMedia = v);
            Toggle(g, Lang.T("Este computador", "This PC"), Lang.T("Processador, memória, bateria e disco.", "Processor, memory, battery and disk."),
                cfg.WidgetSystem, v => cfg.WidgetSystem = v);
            Toggle(g, Lang.T("Clima", "Weather"),
                Lang.T("Da Open-Meteo. Só a cidade que você escolher é enviada.", "From Open-Meteo. Only the city you pick is sent."),
                cfg.WidgetWeather, v => cfg.WidgetWeather = v, true);
            if (cfg.WidgetWeather)
                Row(g, Lang.T("Cidade", "City"), cfg.WeatherPlace ?? Lang.T("Nenhuma ainda.", "None yet."), CityBox());
        }

        UIElement CityBox()
        {
            var box = new TextBox
            {
                Width = 190,
                Height = 32,
                Padding = new Thickness(8, 0, 8, 0),
                VerticalContentAlignment = VerticalAlignment.Center,
                Background = Theme.Solid(Tokens.BgBase),
                Foreground = Theme.Text,
                CaretBrush = Theme.Text,
                BorderBrush = Theme.Solid(Tokens.BorderActive),
                FontSize = Tokens.TypeBody,
            };
            Action find = () =>
            {
                var city = box.Text;
                if (string.IsNullOrWhiteSpace(city)) return;
                box.IsEnabled = false;
                Weather.Find(city, Dispatcher, (place, lat, lon) =>
                {
                    box.IsEnabled = true;
                    if (place == null)
                    {
                        box.Text = Lang.T("Não achei essa cidade", "City not found");
                        box.SelectAll();
                        box.Focus();
                        return;
                    }
                    cfg.WeatherPlace = place;
                    cfg.WeatherLat = lat;
                    cfg.WeatherLon = lon;
                    Weather.Forget();
                    Changed(true);
                });
            };
            box.KeyDown += (s, e) => { if (e.Key == Key.Enter) { e.Handled = true; find(); } };
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            sp.Children.Add(box);
            var b = new TextButton(Lang.T("Buscar", "Search"), find);
            b.Margin = new Thickness(8, 0, 0, 0);
            sp.Children.Add(b);
            return sp;
        }

        void PageIntegrations(Panel p)
        {
            Header(p, Lang.T("Integrações", "Integrations"), Lang.T("O que o CrystalUI usa do Windows.", "What CrystalUI borrows from Windows."));

            var g = Group(p, Lang.T("Apps fixados", "Pinned apps"));
            Row(g, Lang.T("Fixados na barra", "Pinned to the bar"), cfg.Pins.Count + (cfg.Pins.Count == 1 ? " app." : " apps.") + Lang.T(" Traz de volta os fixados da barra do Windows que faltam aqui.", " Brings over taskbar pins that are missing here."),
                new TextButton(Lang.T("Importar da barra do Windows", "Import from the taskbar"), ImportPins, ""));

            g = Group(p, Lang.T("Bandeja do Windows", "Windows tray"));
            Row(g, Lang.T("Ícones da bandeja", "Tray icons"), Lang.T("Mostra a área de notificação original por alguns segundos, para usar o menu de cada ícone.", "Shows the original notification area for a few seconds, so you can use each icon's menu."),
                new TextButton(Lang.T("Mostrar", "Show"), () => { if (App.Dock != null) App.Dock.PeekNativeTray(); }, ""), TaskbarControl.IsHidden);

            g = Group(p, Lang.T("Configurações do Windows", "Windows settings"));
            Row(g, Lang.T("Som", "Sound"), Lang.T("Dispositivos de saída e entrada.", "Output and input devices."), new TextButton(Lang.T("Abrir", "Open"), () => Shell.Run("ms-settings:sound"), ""));
            Row(g, Lang.T("Rede e Internet", "Network & internet"), null, new TextButton(Lang.T("Abrir", "Open"), () => Shell.Run("ms-settings:network"), ""));
            Row(g, Lang.T("Energia e bateria", "Power & battery"), null, new TextButton(Lang.T("Abrir", "Open"), () => Shell.Run("ms-settings:powersleep"), ""));
            Row(g, Lang.T("Cores e transparência", "Colors and transparency"), Lang.T("O vidro da barra depende dos efeitos de transparência do Windows.", "The glass needs Windows transparency effects turned on."), new TextButton(Lang.T("Abrir", "Open"), () => Shell.Run("ms-settings:colors"), ""));
        }

        void ImportPins()
        {
            int added = 0;
            foreach (var pin in Shell.ImportTaskbarPins())
            {
                bool exists = cfg.Pins.Any(c =>
                    (c.Aumid != null && string.Equals(c.Aumid, pin.Aumid, StringComparison.OrdinalIgnoreCase)) ||
                    (c.Target != null && string.Equals(c.Target, pin.Target, StringComparison.OrdinalIgnoreCase)) ||
                    (c.Path != null && string.Equals(c.Path, pin.Path, StringComparison.OrdinalIgnoreCase)));
                if (!exists) { cfg.Pins.Add(pin); added++; }
            }
            Log.Write("imported " + added + " pins");
            Changed(true);
        }

        void PageAdvanced(Panel p)
        {
            Header(p, Lang.T("Avançado", "Advanced"), Lang.T("Manutenção e sessão.", "Maintenance and session."));

            var g = Group(p, Lang.T("Manutenção", "Maintenance"));
            Row(g, Lang.T("Restaurar aparência padrão", "Reset appearance"), Lang.T("Volta vidro, cores, raio e movimento aos valores do design system.", "Puts glass, colors, radius and motion back to the defaults."),
                new TextButton(Lang.T("Restaurar", "Reset"), () => { cfg.ResetLook(); Changed(true); }, ""));
            Row(g, Lang.T("Pasta de configurações", "Settings folder"), Config.Dir, new TextButton(Lang.T("Abrir", "Open"), () => Shell.Run(Config.Dir), ""));

            g = Group(p, Lang.T("Sessão", "Session"));
            Row(g, Lang.T("Reiniciar o CrystalUI", "Restart CrystalUI"), Lang.T("Fecha e abre a barra de novo.", "Closes and reopens the bar."), new TextButton(Lang.T("Reiniciar", "Restart"), App.Restart, ""));
            Row(g, Lang.T("Sair", "Quit"), Lang.T("Fecha o CrystalUI e devolve a barra do Windows.", "Closes CrystalUI and brings back the Windows taskbar."), new TextButton(Lang.T("Sair", "Quit"), App.Quit, "", "danger"));
        }

        void PageAbout(Panel p)
        {
            var hero = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 10) };
            hero.Children.Add(Brand.Symbol(76, Theme.AccentColor));
            var sep = new Border { Width = 1, Height = 48, Background = Theme.Separator, Margin = new Thickness(22, 0, 22, 0), VerticalAlignment = VerticalAlignment.Center };
            hero.Children.Add(sep);
            hero.Children.Add(Theme.Wordmark(44));
            p.Children.Add(hero);
            var tag = Theme.Label(Lang.T("Barra de tarefas flutuante e leve para Windows 10 e 11.", "A light, floating taskbar for Windows 10 and 11."), Tokens.TypeBody, Theme.Muted);
            tag.Margin = new Thickness(0, 0, 0, Tokens.SpaceSection);
            p.Children.Add(tag);

            var g = Group(p);
            Row(g, Lang.T("Versão", "Version"), null, Hint(AppVersion));
            long mem = 0;
            try { using (var proc = Process.GetCurrentProcess()) mem = proc.PrivateMemorySize64; } catch { }
            Row(g, Lang.T("Memória em uso", "Memory in use"), Lang.T("Memória privada do processo da barra.", "Private memory of the bar process."), Hint(Math.Round(mem / 1048576.0) + " MB"));
            Row(g, Lang.T("Tipografia", "Typography"), Lang.T("Manrope (SIL Open Font License 1.1) e Segoe UI Variable.", "Manrope (SIL Open Font License 1.1) and Segoe UI Variable."), null);
            Row(g, Lang.T("Identidade visual", "Visual identity"), Lang.T("Design System v1.0 · símbolo Crystal C.", "Design System v1.0 · Crystal C symbol."), null);
        }
    }
}
