using System;
using System.Collections.Generic;
using System.IO;
using CivSim.Game.Ui;
using CivSim.Sim.Core;
using CivSim.Sim.Politics;
using CivSim.Sim.View;
using Godot;

namespace CivSim.Game;

/// <summary>
/// Development-only scripted UI walk-throughs for screenshots: <c>--scenario=name --shots=/abs/dir</c>.
/// Steps call the same methods the controls call; they never touch simulation state directly.
/// </summary>
public partial class Game
{
    private readonly List<(float At, Action Run)> _scenario = new();
    private float _scenarioClock;
    private int _scenarioIndex;
    private string? _scenarioDir;
    private bool _scenarioActive;

    private void StartScenarioIfRequested()
    {
        string? name = ArgumentValue("--scenario=");
        if (name is null) return;
        _scenarioDir = ArgumentValue("--shots=") ?? Path.GetTempPath();
        // A window that is hidden behind others is not redrawn and every shot would show the first frame: launch with --always-on-top.
        Directory.CreateDirectory(_scenarioDir);
        float t = 1.2f;
        void Step(Action run, float wait = 0.7f) { _scenario.Add((t, run)); t += wait; }
        void Shot(string shot) => Step(() => TakeScenarioShot(shot), 0.4f);
        switch (name)
        {
            case "assign":
                Step(() => OpenResearchWeb(-1));
                Shot("assign-1-web");
                Step(OnCtaPressed);
                Shot("assign-2-after-start");
                Step(() => { if (_selectedResearchProject >= 0) SelectResearchProject(FindDefaultResearchProject()); });
                Step(OnCtaPressed);
                Shot("assign-3-two-slots");
                Step(CloseResearchWeb);
                Shot("assign-4-closed");
                Step(TogglePause);
                Shot("assign-5-paused");
                Step(TogglePause);
                break;
            case "paused-assign":
                Step(() => _session?.SetPaused(true));
                Step(() => OpenResearchWeb(-1));
                Step(OnCtaPressed);
                Shot("pa-1-pending-web");
                Step(CloseResearchWeb);
                Shot("pa-2-pending-bar");
                break;
            case "replace":
                Step(() => OpenResearchWeb(-1));
                Step(OnCtaPressed);
                Step(() => SelectResearchProject(FindDefaultResearchProject()));
                Step(OnCtaPressed);
                Step(() => SelectResearchProject(FindDefaultResearchProject()));
                Step(OnCtaPressed);
                Step(() => SelectResearchProject(FindDefaultResearchProject()));
                Shot("replace-1-all-full");
                Step(OnCtaPressed);
                Shot("replace-2-choose-row");
                Step(() => AssignSelectedToSlot(0));
                Shot("replace-3-replaced");
                break;
            case "almost":
                Step(() => OpenResearchWeb(-1));
                Step(SelectFirstAlmostReady);
                Shot("almost-1-inspector");
                Step(OnCtaPressed);
                Shot("almost-2-queued");
                break;
            case "map":
                Step(() => OpenResearchWeb(-1));
                Step(() => SetResearchView(1), 1.0f);
                Shot("map-1");
                Step(() => { _mapCenterNext = true; SelectFirstAlmostReady(); }, 1.0f);
                Shot("map-2-chain");
                Step(() => _mapView?.FitVisible(), 1.0f);
                Shot("map-3-fit");
                Step(() => SetThemeFilter(1));
                Shot("map-4-kin");
                Step(() => { SetThemeFilter(-1); if (_webSearch is not null) _webSearch.Text = "fire"; _webSignature = int.MinValue; RefreshResearchWebNow(); });
                Shot("map-5-search");
                Step(() => { JumpToSearchResult(); }, 1.0f);
                Shot("map-6-search-jump");
                Step(() => _mapView?.ZoomBy(1.8f), 0.8f);
                Shot("map-7-zoomed");
                Step(() => { MoveWebSelection(0, 1); MoveWebSelection(0, 1); }, 1.0f);
                Shot("map-8-arrows");
                Step(() => { if (_webSearch is not null) _webSearch.Text = ""; SelectResearchProject(FindDefaultResearchProject()); _mapView?.ProjectActivated?.Invoke(_selectedResearchProject); }, 1.0f);
                Shot("map-9-activated");
                Step(() => { if (_current is not null && _catalog is not null) { int ks = _catalog.KeystoneLeaving(Math.Max(0, _current.FocusEra)); if (ks >= 0) SelectResearchProject(ks); _mapCenterNext = true; ScrollToSelected(); } }, 1.0f);
                Shot("map-10-turning-point");
                Step(() => _mapView?.FitVisible(), 1.0f);
                Shot("map-11-turning-point-fit");
                Step(() => { int hafting = _catalog?.IndexOf("STN-04") ?? -1; if (hafting >= 0) SelectResearchProject(hafting); _mapCenterNext = true; ScrollToSelected(); }, 1.0f);
                Shot("map-12-revealed-step");
                Step(() => { SelectResearchProject(FindDefaultResearchProject()); _mapView?.FitVisible(); }, 1.0f);
                Step(() => _mapView?.ZoomBy(0.55f), 0.6f);
                Shot("map-13-zoomed-out");
                Step(() => _mapView?.ZoomBy(0.4f), 0.6f);
                Shot("map-14-far");
                Step(() => _mapView?.FocusNextTurningPoint(), 1.2f);
                Shot("map-15-next-turning-point");
                break;
            case "map-eras":
                // --chapter=iron --research-era=4 --start-minute=20 (or --research-era=3 to see a locked next age): the era lens of the Tree.
                // Focus on Dawn, Roots and Iron; halfway between two ages; a chain through collapsed ages; a search match in a band; a band's
                // tooltip; 1280x720; Reduce motion. docs/MVP/research-tree-era-focus-design.md §5
                Step(() => OpenResearchWeb(-1));
                Step(() => SetResearchView(1), 1.2f);
                Shot("eras-01-open");
                Step(() => _mapView?.FocusEra(0, true), 0.9f);
                Shot("eras-02-dawn");
                Step(() => _mapView?.FocusEra(2, true), 0.9f);
                Shot("eras-03-roots");
                Step(() => _mapView?.FocusEra(4, true), 0.9f);
                Shot("eras-04-iron");
                Step(() => _mapView?.ZoomBy(0.5f), 0.8f);
                Shot("eras-05-iron-wide");
                Step(() => { if (_mapView is not null) { _mapView.ZoomBy(2f); _mapView.LensEra = 2.5f; } }, 0.8f);
                Shot("eras-06-mid-scrub");
                Step(SelectCrossAgeProject, 1.2f);
                Shot("eras-07-chain");
                Step(() => _mapView?.FitVisible(), 1.0f);
                Shot("eras-08-chain-fit");
                Step(() => { SelectResearchProject(FindDefaultResearchProject()); if (_webSearch is not null) _webSearch.Text = "fire"; _webSignature = int.MinValue; RefreshResearchWebNow(); }, 1.0f);
                Shot("eras-09-search-in-band");
                Step(() => { if (_webSearch is not null) _webSearch.Text = ""; _webSignature = int.MinValue; RefreshResearchWebNow(); _mapView?.StepEra(1); }, 0.9f);
                Step(() =>
                {
                    if (_mapView is null) return;
                    Vector2 at = _mapView.BandPoint(Math.Max(0, _mapView.ViewedEra() - 2));
                    GetViewport().WarpMouse(at);
                    Input.ParseInputEvent(new InputEventMouseMotion { Position = at, GlobalPosition = at });
                }, 0.4f);
                Step(() =>
                {
                    if (_mapView is null) return;
                    Vector2 at = _mapView.BandPoint(Math.Max(0, _mapView.ViewedEra() - 2)) + new Vector2(1, 0);
                    Input.ParseInputEvent(new InputEventMouseMotion { Position = at, GlobalPosition = at, Relative = new Vector2(1, 0) });
                }, 1.6f);
                Shot("eras-10-band-tooltip");
                Step(() => GetWindow().Size = new Vector2I(1280, 720), 1.6f);
                Shot("eras-11-1280");
                Step(() => InjectKey(Key.Pagedown), 0.9f);
                Shot("eras-12-1280-pagedown");
                Step(() => { _uiSettings.ReduceMotion = true; InjectKey(Key.Bracketright); }, 0.15f);
                Shot("eras-13-reduce-motion");
                Step(() => _uiSettings.ReduceMotion = false);
                break;
            case "overlays":
                Step(() => SetMapOverlay(1));
                Shot("ov-claims");
                Step(() => SetMapOverlay(2));
                Shot("ov-food");
                Step(() => SetMapOverlay(3));
                Shot("ov-methods");
                Step(() => SetResourcesVisible(true));
                Shot("ov-resources");
                break;
            case "deposits":
                // centres on the known deposit with the most known deposits around it, then shoots it near and far
                Step(() => { CenterOnDepositCluster(); ZoomTo(ZoomPresets[1]); }, 1.2f);
                Shot("deposits-z1");
                Step(() => ZoomTo(ZoomPresets[2]), 1.0f);
                Shot("deposits-z2");
                Step(() => ZoomTo(ZoomPresets[0]), 1.0f);
                Shot("deposits-z0");
                Step(() => ZoomTo(ZoomPresets[3]), 1.0f);
                Shot("deposits-z3");
                break;
            case "moments":
                Step(() => OpenResearchWeb(-1));
                Step(OnCtaPressed);
                Step(CloseResearchWeb);
                Step(() => GrantProject(FindProjectByName("Fire Keeping")));
                Shot("moment-1");
                Step(() => GrantProject(FindProjectByName("Plant Lore")), 1.2f);
                Shot("moment-2");
                Step(() => ToggleChronicle(true));
                Shot("moment-3-chronicle");
                break;
            case "toasts":
                Step(() => ShowToast("Food warning", ToastKind.Critical, "A settlement may go hungry this winter.", 10, key: "t1"));
                Step(() => ShowToast("A world first", ToastKind.Milestone, "Your people were first to learn Fire Keeping.", key: "t2"), 0.3f);
                Step(() => ShowToast("The elders chose Plant Lore", ToastKind.Info, "It fits your leaning.", key: "t3"), 0.3f);
                Shot("toasts");
                break;
            case "menu":
                Step(() => ToggleGameMenu(true));
                Shot("menu");
                Step(() => ToggleGameMenu(false));
                Step(() => ToggleHelp(true));
                Shot("help-controls");
                Step(() => _helpTabs?.Select(1, true));
                Shot("help-research");
                Step(() => ToggleHelp(false));
                Step(OpenSettings);
                Shot("settings");
                break;
            case "skins":
                // Every age skin on the HUD plus a sheet. Use --start-minute=30 --viewer=0 and --always-on-top.
                Step(() => OpenResearchWeb(-1), 1.0f);
                for (int skinEra = 0; skinEra < 10; skinEra++)
                {
                    int e = skinEra;
                    Step(() => { _uiSettings.SkinOverride = e; UiSkin.Refresh(); }, 1.2f);
                    Shot($"skin-{e:00}-{UiSkins.For(e).Slug}-web");
                }
                Step(CloseResearchWeb, 0.6f);
                for (int skinEra = 0; skinEra < 10; skinEra += 3)
                {
                    int e = skinEra;
                    Step(() => { _uiSettings.SkinOverride = e; UiSkin.Refresh(); }, 1.2f);
                    Step(OpenSettings, 0.5f);
                    Shot($"skin-{e:00}-{UiSkins.For(e).Slug}-sheet");
                    Step(CloseSettings, 0.4f);
                }
                Step(() => { _uiSettings.SkinOverride = -1; UiSkin.Refresh(); }, 0.3f);
                break;
            case "diplomacy":
                // One shot per page of the detail pane; the War page twice, the second scrolled to the end of the forces block.
                // --diplomacy-grant: first give the viewer the trade, diplomacy and war research (bronze and iron arms, chariots, siege engines)
                // and declare war on the first people met, so every order and every row of the forces block shows.
                if (HasArgument("--diplomacy-grant"))
                {
                    Step(() =>
                    {
                        int viewer = Math.Max(0, _current?.ViewerCiv ?? 0);
                        foreach (string id in new[] { "TRD-01", "TRD-02", "DIP-03", "WAR-01", "WAR-02", "WAR-03", "WAR-04", "WAR-05", "WAR-06", "WAR-07", "WAR-08", "WAR-09", "HNT-05", "HNT-06", "MET-10" })
                            if (_catalog!.IndexOf(id) is int project and >= 0)
                                _session!.Queue(new Command(_session.Tick, (byte)viewer, CommandKind.CompleteProject, project, 0, 0));
                        _session!.SetPaused(false);
                    }, 4.0f);
                    Step(() =>
                    {
                        ToggleDiplomacy(true);
                        if (_civOrder.Count > 0) { _selectedPoliticsCiv = _civOrder[0]; QueueDiplomacyOrder(PlayerCommands.DeclareWar); }
                    }, 1.5f);
                    // Hold the war (the other side may sue for peace) and queue an assault so the pending row shows.
                    Step(() => { _session!.SetPaused(true); SelectDiplomacyTab(DiploTabWar); if (_current is not null) RefreshDiplomacy(_current); }, 0.6f);
                    Shot("diplomacy-atwar");
                    Step(() => { if (_assaultRow is { Enabled: true }) { QueueAssault(); SelectDiplomacyTab(DiploTabWar); if (_current is not null) RefreshDiplomacy(_current); } }, 0.6f);
                    Shot("diplomacy-assault-queued");
                }
                Step(() => ToggleDiplomacy(true));
                Step(() => SelectDiplomacyTab(DiploTabRelations), 0.4f);
                Shot("diplomacy");
                Step(() => SelectDiplomacyTab(DiploTabTrade), 0.4f);
                Shot("diplomacy-trade");
                Step(() => SelectDiplomacyTab(DiploTabWar), 0.4f);
                Shot("diplomacy-war");
                Step(() => { if (_diploPageScroll is not null) _diploPageScroll.ScrollVertical = int.MaxValue; }, 0.5f);
                Shot("diplomacy-forces");
                // Pick a settlement as the target and select the next people, if there is one.
                Step(() =>
                {
                    if (_destinationSelect is not null && _destinationSelect.ItemCount > 1) { _destinationSelect.Select(1); _selectedTargetSettlement = _destinationSelect.GetItemId(1); }
                    if (_civOrder.Count > 1) { _selectedPoliticsCiv = _civOrder[1]; _selectedTargetSettlement = -1; }
                    SelectDiplomacyTab(DiploTabWar);
                    if (_current is not null) RefreshDiplomacy(_current);
                }, 0.5f);
                Shot("diplomacy-other");
                break;
            case "tile":
                Step(() => { _hoverScreen = new Vector2(800, 450); _hoverActive = true; _hoverMoved = true; _hoverRest = 1; _peekCard = true; _peekAnchor = _hoverScreen; });
                Shot("tile-hover");
                Step(() => { _pinnedTile = _hoverTile; RefreshTileCardNow(_hoverScreen); });
                Shot("tile-pinned");
                Step(() => ZoomTo(ZoomPresets[2]), 1.2f);
                Shot("tile-pinned-z2");
                break;
            case "build-panel":
                // Docs/MVP/30: the Building tab for a town with a fixable stop, one with a stop nothing can fix, and the result of asking for another structure. --start-minute=30 --viewer=1.
                BuildPanelScenario((run, wait) => Step(run, wait), shot => Shot(shot));
                break;
            case "end":
                Step(ShowEndScreen);
                Shot("end");
                break;
            case "industry-enter":
                // --chapter=industry --research-era=7 --start-minute=20: KEY-7 is left for the scenario. The tree is open on Discovery, the age turns, and Continue opens it again:
                // it must come up on the Industry ring (the owner's first-playtest note 1).
                Step(() => OpenResearchWeb(-1), 0.8f);
                Step(() => SetResearchView(1), 1.0f);
                Shot("enter-01-before");
                Step(() => CloseResearchWeb(), 0.5f);
                Step(() => _session!.SetPaused(false));
                Step(() => { int k = _catalog?.IndexOf("KEY-7") ?? -1; if (k >= 0) _session!.Queue(new Command(_session.Tick, 0, CommandKind.CompleteProject, k, 0, 0)); }, 2.5f);
                Step(() => GD.Print($"SCN era report open={_eraReportOpen} era={_current?.FocusEra} mapAge={_mapView?.ViewedEra()}"));
                Shot("enter-02-report");
                Step(ContinueFromEraReport, 1.5f);
                Step(() => GD.Print($"SCN after continue web={_researchWebVisible} era={_current?.FocusEra} viewed={_mapView?.ViewedEra()}"));
                Shot("enter-03-after-continue");
                break;
            case "era-report":
                // --start-minute=20 --viewer=0 (not -1): a fake age change, then Continue, then close Projects.
                Step(() => _session!.SetPaused(false));
                Step(() => HandleEvent(new ViewEvent { Kind = ViewEventKind.EraAdvanced, A = 3, Project = 0, Tick = _current!.Tick, Civ = (sbyte)Math.Max(0, _current.ViewerCiv), Other = -1, Settlement = -1, Figure = -1, Tile = -1, Tier = ViewEventTier.Milestone }, Math.Max(0, _current!.ViewerCiv), _current!), 0.6f);
                Step(() => GD.Print($"SCN era report open={_eraReportOpen} paused={_session!.Paused}"));
                Shot("era-report");
                Step(ContinueFromEraReport, 0.8f);
                Step(() => GD.Print($"SCN after continue web={_researchWebVisible} paused={_session!.Paused}"));
                Shot("era-projects");
                Step(CloseResearchWeb, 0.8f);
                Step(() => GD.Print($"SCN after close paused={_session!.Paused}"));
                break;
            case "zoom":
                Step(() => ZoomTo(ZoomPresets[1]), 1.0f);
                Shot("zoom-z1");
                Step(() => ZoomTo(ZoomPresets[2]), 1.0f);
                Shot("zoom-z2");
                Step(() => ZoomTo(ZoomPresets[3]), 1.0f);
                Shot("zoom-z3");
                break;
            case "input":
                Step(() => GD.Print($"SCN start paused={_session!.Paused} zoom={_zoom:0.00} target={_target} yaw={_yaw:0.00}"));
                Step(() => InjectKey(Key.Space));
                Step(() => GD.Print($"SCN after Space paused={_session!.Paused}"));
                Step(() => InjectKey(Key.T));
                Step(() => GD.Print($"SCN after T web={_researchWebVisible}"));
                Step(() => { GD.Print($"SCN lock before zoomTarget={_zoomTarget:0.00}"); InjectWheel(new Vector2(150, 500), true); InjectWheel(new Vector2(150, 500), true); Input.ParseInputEvent(new InputEventMagnifyGesture { Position = new Vector2(150, 500), Factor = 1.2f }); Input.ParseInputEvent(new InputEventPanGesture { Position = new Vector2(150, 500), Delta = new Vector2(0, -3) }); });
                Step(() => GD.Print($"SCN lock after wheel/pinch/scroll over web zoomTarget={_zoomTarget:0.00}"));
                Step(() => InjectKey(Key.Space));
                Step(() => GD.Print($"SCN Space inside web paused={_session!.Paused}"));
                Step(() => InjectKey(Key.Key1));
                Step(() => GD.Print($"SCN key 1 in web slot0={_current!.FocusSlotProject[0]} pending0={_pendingProject[0]}"));
                Shot("input-web-after-1");
                Step(() => InjectKey(Key.Escape));
                Step(() => GD.Print($"SCN Esc closes web={!_researchWebVisible} menuOpen={_gameMenuOpen}"));
                Step(() => InjectKey(Key.Escape));
                Step(() => GD.Print($"SCN Esc with nothing open: menuOpen={_gameMenuOpen}"));
                Step(() => InjectKey(Key.Escape));
                Step(() => GD.Print($"SCN Esc closes menu: menuOpen={_gameMenuOpen}"));
                Step(() => InjectKey(Key.O));
                Step(() => GD.Print($"SCN O diplomacy={_diplomacyOpen}"));
                Step(() => InjectKey(Key.Escape));
                Step(() => GD.Print($"SCN Esc closes diplomacy={!_diplomacyOpen}"));
                Step(() => InjectWheel(new Vector2(800, 450), true));
                Step(() => InjectWheel(new Vector2(800, 450), true), 0.9f);
                Step(() => GD.Print($"SCN wheel up x2 zoomTarget={_zoomTarget:0.00} zoom={_zoom:0.00}"));
                Step(() => InjectDrag(new Vector2(700, 400), new Vector2(800, 400)), 0.6f);
                Step(() => GD.Print($"SCN left-drag target={_target}"));
                Step(() => InjectRightDrag(new Vector2(700, 400), new Vector2(760, 420)), 0.6f);
                Step(() => GD.Print($"SCN right-drag yaw={_yaw:0.00} pitch={_pitch:0.00}"));
                Step(() => InjectKey(Key.B));
                Step(() => GD.Print($"SCN B beaconMode={_beaconMode}"));
                Step(() => InjectClick(new Vector2(800, 450), MouseButton.Right));
                Step(() => GD.Print($"SCN right-click placed nothing; beaconMode={_beaconMode} queueEvents ok"));
                Step(() => InjectKey(Key.Key3));
                Step(() => GD.Print($"SCN key 3 (zoom Z3) zoomTarget={_zoomTarget:0.00}"), 1.0f);
                Step(() => InjectKey(Key.H));
                Step(() => GD.Print($"SCN H help={_helpOpen} modal={_ui.AnyModal}"));
                Step(() => InjectKey(Key.Space));
                Step(() => GD.Print($"SCN Space in help paused={_session!.Paused}"));
                Step(() => InjectKey(Key.Escape));
                Step(() => GD.Print($"SCN Esc closes help={!_helpOpen}"));
                break;
            case "popovers":
                Step(() => OpenResearchWeb(-1));
                Step(OnCtaPressed);
                Step(SelectFirstAlmostReady);
                Step(OnCtaPressed);
                Step(ToggleQueuePopover);
                Shot("pop-queue");
                Step(CloseQueuePopover);
                Step(ToggleLeaningPopover);
                Shot("pop-leaning");
                Step(CloseLeaningPopover);
                Step(CloseResearchWeb);
                Step(() => OpenSlotMenu(0, new Vector2(300, 800)));
                Shot("pop-slotmenu");
                break;
            case "session":
                Step(SaveQuickMatch);
                Shot("session-saved");
                Step(LoadQuickMatch, 1.5f);
                Shot("session-loaded");
                Step(() => StartNewMatch(unchecked(_matchSeed + 1)), 1.5f);
                Shot("session-newmatch");
                break;
            case "beacon":
                Step(() => GrantProject(FindProjectByName("Songlines")), 1.5f);
                Step(() => GD.Print($"SCN beacons allowed={_current!.FocusBeaconsAllowed} placed={_current.FocusBeaconsPlaced}"));
                Step(() => InjectKey(Key.B));
                Step(() => GD.Print($"SCN beaconMode={_beaconMode}"));
                Step(() => InjectClick(new Vector2(900, 380), MouseButton.Left), 2.0f);
                Step(() => { TryPickTile(new Vector2(900, 380), out int pt); GD.Print($"SCN after click placed={_current!.FocusBeaconsPlaced} count={_current.BeaconCount} beaconTile={(_current.BeaconCount > 0 ? _current.BeaconTile[0] : -1)} pickedTile={pt} settlementTile={_current.SettlementTile[0]} w={_width}"); });
                Shot("beacon-placed");
                Step(() => ZoomTo(ZoomPresets[1]), 1.0f);
                Shot("beacon-z1");
                break;
            case "glide":
                Step(() => { FrameCapital(); _target += new Vector3(1.5f, 0, 1.0f); ZoomTo(9.0f); }, 1.6f);
                for (int i = 0; i < 6; i++)
                {
                    int n = i;
                    Step(() => GD.Print($"SCN glide {n} alpha={FrameAlpha(_renderTick):0.00} tick={_renderTick:0.0}"), 0.0f);
                    Step(() => TakeScenarioShot($"glide-{n}"), 0.2f);
                }
                break;
            case "legends":
                // Needs --legend-debug: three people become Legends a few frames in, and one of them later dies with a relief to remember them.
                Step(() => { }, 6.0f);
                Shot("legends-1-toast");
                Step(() => ToggleChronicle(true), 0.8f);
                Shot("legends-2-chronicle");
                Step(() => ToggleChronicle(false), 0.3f);
                Step(() => { }, 5.0f);
                Step(() => OpenPeoplePanel(PeopleTab.Overview, int.MinValue), 1.0f);
                Step(ShowLegendsSection, 0.6f);
                Shot("legends-3-people-sheet");
                Step(ClosePeoplePanel, 0.3f);
                Step(() => ToggleChronicle(true), 0.8f);
                Shot("legends-4-chronicle-after-death");
                break;
            case "disc-town":
                // a Discovery town at three distances (use --discovery-playtest --research-era=6 --dev-disc-works --dev-harbor --looks-debug): the works, soot, canal, harbor cues
                Step(() => { FrameCapital(); ZoomTo(7.0f); }, 2.5f);
                Shot("disc-town-a");
                Step(() => ZoomTo(4.2f), 1.2f);
                Shot("disc-town-b");
                Step(() => { _yawTarget = Mathf.DegToRad(150.0f); ZoomTo(4.2f); }, 1.4f);
                Shot("disc-town-c");
                break;
            case "ind-town":
                // an Industry town at three distances (--chapter=industry --research-era=7 --start-minute=20 --viewer=0 --dev-ind-works; add =strike to idle the works, --looks-debug for the hex looks): docs/MVP/46
                Step(() => { FrameCapital(); ZoomTo(7.0f); }, 2.5f);
                Shot("ind-town-a");
                Step(() => ZoomTo(4.2f), 1.2f);
                Shot("ind-town-b");
                Step(() => { _yawTarget = Mathf.DegToRad(150.0f); ZoomTo(4.2f); }, 1.4f);
                Shot("ind-town-c");
                Step(() => { _yawTarget = Mathf.DegToRad(30.0f); ZoomTo(15.0f); }, 2.0f);
                Shot("ind-town-wide");
                // the line to each other own town, up close: the track, the poles, the train and its smoke, the lamps at the town end
                Step(() => { if (_current!.SettlementCount > 1) FocusTileNow(_current.SettlementTile[1], 4.0f); }, 3.5f);
                Shot("ind-town-line1");
                Step(() => { if (_current!.SettlementCount > 2) FocusTileNow(_current.SettlementTile[2], 4.0f); }, 3.5f);
                Shot("ind-town-line2");
                for (int k = 0; k < 3; k++)
                {
                    float zoomIn = k == 0 ? 2.2f : 1.4f, yawDeg = 20.0f + 40.0f * k;
                    Step(() =>
                    {
                        Vector3 train = (Vector3)_visualRenderer!.Call("train_focus");
                        _moveAnimating = false; _target = train; _yaw = _yawTarget = Mathf.DegToRad(yawDeg); _pitch = Mathf.DegToRad(30.0f); ZoomTo(zoomIn); UpdateCamera();
                    }, 1.2f);
                    Shot($"ind-town-train{k}");
                }
                break;
            case "mod-town":
                // Modern assets on generated settlement terrain: --chapter=modern --dev-modern-works; optional
                // --start-minute=N --autoplay-start adds naturally grown towns; --modern-night holds the
                // cosmetic night look for a natural Modern-frame capture without injecting any Modern works.
                Step(() =>
                {
                    if (HasArgument("--modern-clean-view"))
                    {
                        if (_hudLayer is not null) _hudLayer.Visible = false;
                        if (_scrimLayer is not null) _scrimLayer.Visible = false;
                    }
                    if (HasArgument("--modern-night")) _visualRenderer!.Call("set_dev_night", true);
                    bool rivalFocus = HasArgument("--modern-focus-rival");
                    int modernFocus = HasArgument("--modern-focus") || rivalFocus ? BestVisibleModernTown(rivalFocus) : -1;
                    if (modernFocus >= 0)
                    {
                        GD.Print($"MODERN capture focus settlement={_current!.SettlementIndex[modernFocus]} civ={_current.SettlementCiv[modernFocus]} skyline={_current.Modern.SettlementSkylineFlags[modernFocus]} rival_only={rivalFocus}");
                        FocusTileNow(_current.SettlementTile[modernFocus], 7.0f);
                    }
                    else { FrameCapital(); ZoomTo(7.0f); }
                    if (HasArgument("--modern-focus-aircraft"))
                    {
                        Vector3 plane = (Vector3)_visualRenderer!.Call("modern_aircraft_focus");
                        if (plane != Vector3.Zero)
                        {
                            _moveAnimating = false; _target = plane; _yaw = _yawTarget = Mathf.DegToRad(25.0f); _pitch = Mathf.DegToRad(30.0f); ZoomTo(1.5f); UpdateCamera();
                        }
                    }
                }, 2.5f);
                Shot("mod-town-a");
                Step(() => ZoomTo(4.2f), 1.2f);
                Shot("mod-town-b");
                Step(() => { _yawTarget = Mathf.DegToRad(150.0f); ZoomTo(4.2f); }, 1.4f);
                Shot("mod-town-c");
                Step(() => { _yawTarget = Mathf.DegToRad(30.0f); ZoomTo(15.0f); }, 2.0f);
                Shot("mod-town-wide");
                Step(() =>
                {
                    int home = -1, other = -1;
                    for (int i = 0; i < _current!.SettlementCount; i++)
                    {
                        if (_current.SettlementCiv[i] != Math.Max(0, _current.ViewerCiv) ||
                            (_current.SettlementFlags[i] & (ushort)SettlementViewFlags.Remembered) != 0) continue;
                        if (home < 0) home = _current.SettlementTile[i];
                        else if (other < 0 && _current.SettlementTile[i] != home) other = _current.SettlementTile[i];
                    }
                    if (home >= 0 && other >= 0) FocusBetween(home, other);
                }, 2.5f);
                Shot("mod-town-route");
                Step(() => ZoomTo(3.0f), 1.2f);
                Shot("mod-town-route-close");
                if (HasArgument("--modern-night")) Step(() => _visualRenderer!.Call("set_dev_night", false), 0.2f);
                break;
            case "mod-town-cost":
                // Matched real-world Modern renderer counters. Run once with and once without --dev-modern-works.
                {
                    string condition = HasArgument("--dev-modern-works") ? "forced" : "baseline";
                    Step(() =>
                    {
                        _session?.SetPaused(true);
                        _visualRenderer!.Call("lock_season", 0);
                        FrameCapital(true);
                        ZoomTo(7.0f);
                    }, 2.5f);
                    Step(() => PrintRenderCost($"modern-town-{condition}-z7", 7.0f), 1.0f);
                    Step(() => ZoomTo(4.2f), 2.0f);
                    Step(() => PrintRenderCost($"modern-town-{condition}-z4.2", 4.2f), 1.0f);
                    Step(() => ZoomTo(15.0f), 2.0f);
                    Step(() => PrintRenderCost($"modern-town-{condition}-z15", 15.0f), 0.5f);
                }
                break;
            case "outbreak":
                // the sickness cues (docs/MVP/32 §8.4), with --dev-outbreak (a chain of four sick towns and two old jumps): the ordinary map, then the Health layer, at the region and close up
                {
                    var ownTiles = new System.Collections.Generic.List<int>();
                    Step(() =>
                    {
                        var f = _current!;
                        for (int r = 0; r < f.SettlementCount; r++)
                            if (f.SettlementCiv[r] == Math.Max(0, f.ViewerCiv) && (f.SettlementFlags[r] & (ushort)SettlementViewFlags.Remembered) == 0 && f.SettlementPopulation[r] > 0) ownTiles.Add(f.SettlementTile[r]);
                        if (ownTiles.Count > 1)
                        {
                            int t0 = ownTiles[0], w0 = f.Width;
                            ownTiles.Sort((x, y) => (((x % w0 - t0 % w0) * (x % w0 - t0 % w0)) + ((x / w0 - t0 / w0) * (x / w0 - t0 / w0))).CompareTo(((y % w0 - t0 % w0) * (y % w0 - t0 % w0)) + ((y / w0 - t0 / w0) * (y / w0 - t0 / w0))));
                            _moveAnimating = false; FocusBetween(ownTiles[0], ownTiles[Math.Min(2, ownTiles.Count - 1)]);
                        }
                    }, 3.5f);
                    Step(() => { if (ownTiles.Count > 1) FocusBetween(ownTiles[0], ownTiles[Math.Min(2, ownTiles.Count - 1)]); }, 3.5f);
                    Shot("outbreak-a-map");
                    Step(() => SetMapOverlay(9), 3.0f);
                    Shot("outbreak-b-health");
                    Step(() => { if (ownTiles.Count > 0) FocusTileNow(ownTiles[0], 4.5f); }, 3.0f);
                    Shot("outbreak-c-health-close");
                    Step(() => { SetMapOverlay(9); if (ownTiles.Count > 1) FocusTileNow(ownTiles[1], 4.5f); }, 3.0f);
                    Shot("outbreak-d-map-close");
                }
                break;
            case "ind-natural":
                // a natural Industry match (--chapter=industry --autoplay-start --start-minute=N, no dev flags): print what the realm has built, then photograph its three most industrial own towns (docs/MVP/46 §7b)
                Step(() =>
                {
                    var f = _current!;
                    int viewerCiv = Math.Max(0, f.ViewerCiv);
                    var ind = f.Industry;
                    var ranked = new System.Collections.Generic.List<(int score, int tile)>();
                    int watt = 0, mills = 0, conv = 0, gen = 0, strike = 0, lit = 0, sewer = 0, rail = 0, tele = 0, water = 0, poly = 0, museum = 0, terrace = 0;
                    for (int r = 0; r < f.SettlementCount; r++)
                    {
                        if (f.SettlementCiv[r] != viewerCiv || (f.SettlementFlags[r] & (ushort)SettlementViewFlags.Remembered) != 0) continue;
                        int w2 = ind.WattEngines[r], m2 = ind.Mills[r], c2 = ind.Converters[r], g2 = ind.Generators[r];
                        watt += w2; mills += m2; conv += c2; gen += g2; strike += ind.Strike[r]; lit += ind.Lit[r]; sewer += ind.Sewer[r]; rail += ind.Rail[r] > 0 ? 1 : 0; tele += ind.Telegraph[r] > 0 ? 1 : 0;
                        water += ind.Waterworks[r] > 0 ? 1 : 0; poly += ind.Polytechnic[r] > 0 ? 1 : 0; museum += ind.Museum[r] > 0 ? 1 : 0; terrace += ind.Terrace[r];
                        ranked.Add((w2 * 3 + m2 * 3 + c2 * 3 + g2 * 3 + ind.Strike[r] * 6 + ind.Lit[r] * 2 + ind.Sewer[r] + ind.Waterworks[r] + ind.Rail[r] + ind.Terrace[r], f.SettlementTile[r]));
                    }
                    ranked.Sort((a, b) => b.score.CompareTo(a.score));
                    _natural = ranked.Count > 0 ? ranked.GetRange(0, Math.Min(3, ranked.Count)).ConvertAll(x => x.tile) : new System.Collections.Generic.List<int>();
                    GD.Print($"NATCENSUS own={ranked.Count} watt={watt} mills={mills} converters={conv} generators={gen} strikes={strike} lit={lit} sewers={sewer} railTowns={rail} telegraphTowns={tele} waterworks={water} polytechnics={poly} museums={museum} terraces={terrace} top={string.Join(',', _natural)}");
                    FrameCapital(); ZoomTo(9.0f);
                }, 3.0f);
                Shot("ind-natural-realm");
                for (int k = 0; k < 3; k++)
                {
                    int kk = k;
                    Step(() => { if (kk < _natural.Count) FocusTileNow(_natural[kk], 3.4f); }, 3.5f);
                    Shot($"ind-natural-town{kk}");
                    Step(() => { if (kk < _natural.Count) { _yawTarget = Mathf.DegToRad(140.0f); FocusTileNow(_natural[kk], 2.6f); } }, 3.0f);
                    Shot($"ind-natural-town{kk}b");
                }
                break;
            case "ind-coast":
                // the Industry sea works at a town that really stands on a coast (--dev-ind-coast, docs/MVP/46 §7b): the quay, the ironclad out on the water, the coaling and cable stations and the battery on the shore
                foreach (var (shotName, zoom, pitchDeg, yawDeg) in new[] { ("a", 4.5f, 38.0f, 0.0f), ("b", 3.0f, 30.0f, 60.0f), ("c", 3.0f, 30.0f, 180.0f), ("d", 3.0f, 30.0f, 300.0f), ("wide", 8.0f, 45.0f, 0.0f) })
                {
                    string nm = shotName; float zm2 = zoom, pt = pitchDeg, yw = yawDeg;
                    Step(() =>
                    {
                                int focusTile = ArgumentValue("--focus-tile=") is { } ft && int.TryParse(ft, out int ftv) ? ftv : _devCoastTile;   // --focus-tile=N: photograph that tile instead of the coastal town
                        if (focusTile >= 0) FocusTileNow(focusTile, zm2);
                        _pitch = Mathf.DegToRad(pt); _yaw = _yawTarget = Mathf.DegToRad(yw);
                        UpdateCamera();
                    }, 3.5f);
                    Shot($"ind-coast-{nm}");
                }
                break;
            case "mod-cost":
                // renderer counters for the Modern gallery (docs/MVP/47 §10): the whole stage is the worst case, every work lit and smoking, traffic and aircraft moving, the launch playing. Camera spots over the
                // densest rows at the game zoom; compare each against the Industry forced town (ind-cost) and the budget of +120 draw calls and +20 emitters
                Step(() =>
                {
                    if (_hudLayer is not null) _hudLayer.Visible = false;
                    if (_scrimLayer is not null) _scrimLayer.Visible = false;
                    _visualRenderer!.Call("lock_season", 0);
                    _session!.SetPaused(true);
                    FrameCapital(true);
                }, 1.5f);
                Step(() =>
                {
                    Vector3 o = (Vector3)_visualRenderer!.Call("show_modern_gallery");
                    _moveAnimating = false; _target = o; _yaw = _yawTarget = Mathf.DegToRad(0.0f); _pitch = Mathf.DegToRad(52.0f); UpdateCamera();
                }, 1.5f);
                foreach (var (cname, cdz, czoom) in new[] { ("city", 5.6f, 5.0f), ("power-oil", -4.6f, 5.0f), ("road-air", 12.0f, 5.0f), ("works", -17.0f, 5.0f), ("war-pad", -26.0f, 5.0f), ("props", -36.0f, 5.0f) })
                {
                    string cn = cname; float dz = cdz, zm = czoom;
                    Step(() => { var oo = (Vector3)_visualRenderer!.Call("show_modern_gallery_origin"); _target = new Vector3(oo.X, oo.Y, oo.Z + dz); ZoomTo(zm); UpdateCamera(); }, 2.5f);
                    Step(() => PrintRenderCost($"mod-{cn}", zm), 0.5f);
                }
                break;
            case "ind-cost":
                // renderer counters for the town on screen (docs/MVP/46 §10): run once with --dev-ind-works and once with --dev-disc-works (Discovery chapter) at the same zoom to compare
                foreach (float costZoom in new[] { 7.0f, 4.2f, 15.0f })
                {
                    float cz = costZoom;
                    Step(() => { FrameCapital(); ZoomTo(cz); }, 3.0f);
                    Step(() =>
                    {
                        int emitters = 0;
                        var stack = new System.Collections.Generic.Stack<Node>();
                        stack.Push(GetTree().Root);
                        while (stack.Count > 0)
                        {
                            Node n = stack.Pop();
                            if (n is GpuParticles3D) emitters++;
                            foreach (Node c in n.GetChildren()) stack.Push(c);
                        }
                        GD.Print($"COST zoom={cz} drawCalls={Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame)} objects={Performance.GetMonitor(Performance.Monitor.RenderTotalObjectsInFrame)} "
                            + $"primitives={Performance.GetMonitor(Performance.Monitor.RenderTotalPrimitivesInFrame)} emitters={emitters} fps={Performance.GetMonitor(Performance.Monitor.TimeFps)} "
                            + $"processMs={Performance.GetMonitor(Performance.Monitor.TimeProcess) * 1000.0:F2}");
                    }, 0.5f);
                }
                Step(() => GD.Print($"KIT modern_built={_visualRenderer!.Call("modern_kit_built")}"), 0.2f);
                break;
            case "ind-night":
                // the Industry town after dark (the ind-town flags): lamps, windows, furnaces, the converter's flame, the hall's glow; a dev look, the game plays it as the KEY-8 Moment
                Step(() => { _visualRenderer!.Call("set_dev_night", true); FrameCapital(); ZoomTo(7.0f); }, 3.0f);
                Shot("ind-night-a");
                Step(() => ZoomTo(4.2f), 1.5f);
                Shot("ind-night-b");
                Step(() => { _yawTarget = Mathf.DegToRad(150.0f); ZoomTo(4.2f); }, 1.4f);
                Shot("ind-night-c");
                Step(() => _visualRenderer!.Call("set_dev_night", false), 0.2f);
                break;
            case "ind-moment":
                // the KEY-8 Moment as the game plays it: dusk falls for a few seconds and the day comes back
                Step(() => { FrameCapital(); ZoomTo(5.0f); }, 2.5f);
                Shot("ind-moment-0-day");
                Step(() => _visualRenderer!.Call("play_night_moment", 5.0f), 2.0f);
                Shot("ind-moment-1-dusk");
                Step(() => { }, 5.5f);
                Shot("ind-moment-2-day-again");
                break;
            case "modern-moment":
                // The KEY-9 night Moment: nine seconds of dusk over a live Modern map, then the day returns (docs/MVP/47 §5.4).
                if (_hudLayer is not null) _hudLayer.Visible = false;
                if (_scrimLayer is not null) _scrimLayer.Visible = false;
                Step(() => { FrameCapital(true); ZoomTo(5.0f); }, 2.5f);
                if (HasArgument("--modern-focus-aircraft"))
                {
                    Step(() =>
                    {
                        Vector3 plane = (Vector3)_visualRenderer!.Call("modern_aircraft_focus");
                        if (plane != Vector3.Zero)
                        {
                            _moveAnimating = false; _target = plane; _yaw = _yawTarget = Mathf.DegToRad(25.0f); _pitch = Mathf.DegToRad(30.0f); ZoomTo(1.5f); UpdateCamera();
                        }
                    }, 0.4f);
                }
                Shot("modern-moment-0-day");
                Step(() => _visualRenderer!.Call("play_night_moment", 9.0f), 2.0f);
                Shot("modern-moment-1-dusk");
                Step(() => { }, 8.0f);
                Shot("modern-moment-2-day-again");
                break;
            case "disc-states":
                // the Discovery work states (use the disc-town flags plus --dev-disc-states; add --dev-disc-pumped for a pumped pit with its pipe and stream): dormant and blocked marks, the reason lines on the town's card, a flooded (or pumped) pit, a wreck, the independent colony flag
                Step(() => { FrameCapital(); ZoomTo(5.0f); }, 2.5f);
                Shot("disc-states-a");
                Step(() => { _pinnedTile = _current!.SettlementTile[0]; RefreshTileCardNow(new Vector2(800.0f, 300.0f)); }, 1.0f);
                Shot("disc-states-card");
                Step(() => { _pinnedTile = -1; HideTileCard(); }, 0.4f);
                Step(() => FocusTileNow(DevPitTile, 2.6f), 2.0f);
                Shot("disc-states-pit");
                Step(() => FocusTileNow(DevPitTile, 1.7f), 1.5f);
                Shot("disc-states-pit-close");
                Step(() => FocusTileNow(DevWreckTile, 2.6f), 2.0f);
                Shot("disc-states-wreck");
                break;
            case "disc-more":
                // cargo crates, an imported crop, a build site, a cane field, the founding Moment and the anchor (the disc-town flags plus --dev-disc-more and --dev-disc-site=factory)
                Step(() => { FrameCapital(); ZoomTo(7.0f); }, 2.5f);
                Shot("disc-more-a");
                Step(() => ZoomTo(4.2f), 1.5f);
                Shot("disc-more-b");
                Step(() => { _yawTarget = Mathf.DegToRad(150.0f); ZoomTo(4.2f); }, 1.4f);
                Shot("disc-more-c");
                Step(() => { _yawTarget = Mathf.DegToRad(-90.0f); ZoomTo(4.2f); }, 1.4f);
                Shot("disc-more-d");
                Step(() => { _yawTarget = Mathf.DegToRad(-90.0f); ZoomTo(6.0f); }, 1.4f);
                Shot("disc-more-e");
                Step(() => { _yawTarget = 0f; }, 0.2f);
                Step(() => FocusTileNow(DevCaneTile, 2.6f), 2.0f);
                Shot("disc-more-cane");
                Step(() => FocusTileNow(DevFoundingTile, 2.6f), 2.0f);
                Shot("disc-more-founding");
                break;
            case "disc-harbor":
                // the quay, the galleon with its anchor and the free colony's flag (use the disc-more flags plus --dev-sea --dev-harbor --dev-colony=4; --dev-sea turns two tiles beside the start into sea, the start is never coastal)
                Step(() => { _session?.SetPaused(true); FrameCapital(); ZoomTo(7.0f); }, 2.5f);
                Shot("disc-harbor-a");
                for (int i = 0; i < 6; i++)
                {
                    float yaw = Mathf.DegToRad(i * 60.0f);
                    Step(() => { _yawTarget = yaw; ZoomTo(3.6f); }, 1.4f);
                    Shot($"disc-harbor-yaw{i}");
                }
                Step(() => { _yawTarget = 0f; FocusTileNow(_current!.SettlementTile[0], 1.5f); }, 1.8f);
                Shot("disc-harbor-flag");
                Step(() => { _yawTarget = Mathf.DegToRad(150.0f); FocusTileNow(_current!.SettlementTile[0], 1.5f); }, 1.8f);
                Shot("disc-harbor-flag2");
                Step(() => { _yawTarget = 0f; FocusTileNow(_current!.SettlementTile[0], 0.8f); _target += new Vector3(0.34f, 0f, -0.18f); }, 1.8f);
                Shot("disc-harbor-flag-close");
                break;
            case "disc-night":
                // the Discovery works and cues after dark (the disc-more flags plus --dev-disc-states for the dormant and blocked contrast): lit windows, furnace and boiler glow, the free colony's flag; a dev-only look, the game has no night
                Step(() => { _visualRenderer!.Call("set_dev_night", true); FrameCapital(); ZoomTo(7.0f); }, 3.0f);
                Shot("disc-night-a");
                Step(() => ZoomTo(4.2f), 1.5f);
                Shot("disc-night-b");
                Step(() => { _yawTarget = Mathf.DegToRad(150.0f); ZoomTo(4.2f); }, 1.4f);
                Shot("disc-night-c");
                Step(() => { _yawTarget = Mathf.DegToRad(-90.0f); ZoomTo(3.4f); }, 1.4f);
                Shot("disc-night-d");
                Step(() => _visualRenderer!.Call("set_dev_night", false), 0.2f);
                break;
            case "disc-turnpike":
                // a turnpike (use the disc flags plus --dev-disc-more --dev-roads and --looks-debug): the toll gate two tiles out from the town and the coach shuttling to it
                Step(() => { FrameCapital(); ZoomTo(7.0f); }, 2.5f);
                Shot("disc-turnpike-a");
                Step(() => { _target = (Vector3)_visualRenderer!.Call("turnpike_focus"); ZoomTo(2.4f); }, 2.0f);
                Shot("disc-turnpike-b");
                Step(() => { ZoomTo(3.4f); _session!.SetPaused(false); _session.SetSpeedIndex(3); }, 3.0f);
                for (int i = 0; i < 6; i++)
                {
                    int n = i;
                    Shot($"disc-turnpike-run{n}");
                    Step(() => { }, 2.5f);
                }
                break;
            case "rival-key7":
                // a rival's Industrial Revolution (docs/MVP/39 §8.5, A-14): the notice in the rival's colour, once each, for two rivals, with no place and no clock
                Step(() => { ShowRivalAgeToast(1, 7); ShowRivalAgeToast(2, 7); ShowRivalAgeToast(1, 7); }, 1.2f);
                Shot("rival-key7");
                break;
            case "disc-crop":
                // the imported crop on a town's plots: let the town farm for a while first (use the disc-more flags, without --paused)
                Step(() => { _session!.SetPaused(false); _session.SetSpeedIndex(3); }, 70.0f);
                Step(() => { _session!.SetPaused(true); FrameCapital(); ZoomTo(4.2f); }, 2.0f);
                Shot("disc-crop-a");
                Step(() => { _yawTarget = Mathf.DegToRad(150.0f); ZoomTo(4.2f); }, 1.4f);
                Shot("disc-crop-b");
                break;
            case "tools":
                Step(() => { FrameCapital(); ZoomTo(2.0f); }, 2.0f);
                Step(() => _session!.SetPaused(true), 0.3f);
                Shot("tools-a");
                break;
            case "decor":
                Step(() =>
                {
                    foreach (string id in new[] { "BEL-02", "TER-03", "STN-10", "FIB-02", "CER-02", "FIB-07", "BEL-05", "COM-04", "FIR-08", "MET-02",
                        "SEA-03", "MEC-02", "DEF-03", "HNT-05", "BEL-01", "GOV-01", "MIN-03", "INQ-02", "BLD-05", "FIB-05", "WOD-03" })
                        GrantProject(_catalog!.IndexOf(id));
                }, 4.0f);
                Step(() => { FrameCapital(); ZoomTo(4.5f); }, 1.5f);
                Shot("decor-a");
                Step(() => { ZoomTo(3.0f); }, 1.2f);
                Shot("decor-b");
                break;
            case "megalith":
                Step(() => { GrantProject(FindProjectByName("Megalith Raising")); _session!.SetSpeedIndex(2); }, 1.2f);
                Step(() => { _target = (Vector3)_visualRenderer!.Call("monument_focus"); ZoomTo(4.2f); }, 0.2f);
                for (int i = 0; i < 7; i++)
                {
                    int n = i;
                    Shot($"mega-haul-{n}");
                    Step(() => { }, 0.9f);
                }
                Step(() => _session!.SetSpeedIndex(3), 20.0f);
                Shot("mega-mid");
                Step(() => { }, 14.0f);
                Shot("mega-lintel");
                Step(() => { }, 16.0f);
                Shot("mega-final");
                Step(() => ZoomTo(7.0f), 0.8f);
                Shot("mega-wide");
                break;
            case "trails":
                Step(() => { _session!.SetSpeedIndex(0); _target = (Vector3)_visualRenderer!.Call("trail_focus"); ZoomTo(7.0f); }, 1.5f);
                Shot("trail-a");
                Step(() => { ZoomTo(14.0f); }, 1.0f);
                Shot("trail-b");
                Step(() => { ZoomTo(4.0f); }, 1.0f);
                Shot("trail-close");
                Step(() =>
                {
                    GrantProject(FindProjectByName("Landmarks & Trails"));
                    GrantProject(FindProjectByName("Exchange Networks"));
                    ZoomTo(7.0f);
                }, 2.5f);
                Shot("trail-worn");
                Step(() => ZoomTo(26.0f), 1.5f);
                Shot("trail-wide");
                break;
            case "boats":
                Step(() => { FrameCapital(); ZoomTo(3.8f); _session!.SetSpeedIndex(1); }, 1.0f);
                foreach (string boat in new[] { "Floats & Rafts", "Bark & Hide Canoes", "Dugout Canoes", "Outriggers" })
                {
                    string boatName = boat;
                    Step(() => GrantProject(FindProjectByName(boatName)), 2.2f);
                    Shot("boats-" + boatName.Split(' ')[0].ToLowerInvariant());
                }
                Step(() => ZoomTo(2.4f), 1.0f);
                Shot("boats-close");
                break;
#if DEBUG
            case "voyage":
                // needs: --start-minute=15 --dev-island-colony (debug builds): civ 0's fighters now live on an island
                Step(() =>
                {
                    _session!.Queue(PlayerCommands.LaunchRaidAgainst(_session.Tick, 0, 1, 8));
                    _session.SetSpeedIndex(2);
                }, 1.0f);
                for (int i = 0; i < 30; i++)
                    Step(() =>
                    {
                        if (_voyageFound || _current is null) return;
                        for (int f = 0; f < _current.FigureCount; f++)
                        {
                            int tile = _current.FigureTile[f];
                            if (_current.FigureActivity[f] != (byte)FigureActivity.OnRaid || _session!.World.Tiles[tile].IsLand) continue;
                            _voyageFound = true;
                            int width = _current.Width;
                            Vector3 c = TileCenter(tile % width, tile / width);
                            MoveCameraTo(new Vector3(c.X, 0, c.Z), 3.4f, instant: true);
                            _session.SetPaused(true);
                            break;
                        }
                    }, 0.45f);
                Step(() => { }, 0.6f);
                Shot("voyage-a");
                Step(() => { _session!.SetPaused(false); _session.SetSpeedIndex(0); }, 1.5f);
                Shot("voyage-b");
                break;
#endif
            case "signals":
                Step(() => { _session!.SetSpeedIndex(0); GrantProject(FindProjectByName("Signal Fires & Drums")); }, 2.0f);
                Step(() => { GD.Print($"SCN signals posts={(int)_visualRenderer!.Call("signal_count")}"); _target = (Vector3)_visualRenderer!.Call("signal_focus"); ZoomTo(7.0f); }, 1.0f);
                for (int i = 0; i < 4; i++)
                {
                    int n = i;
                    Shot($"signals-{n}");
                    Step(() => { }, 1.7f);
                }
                Step(() => ZoomTo(2.8f), 1.0f);
                Shot("signals-close");
                Step(() => ZoomTo(26.0f), 1.2f);
                Shot("signals-wide");
                break;
            case "dogs":
                // --start-minute=14: learn Wolf Companions and Travois & Sledges, then follow a village dog and a dog hauling along a trail
                Step(() => { FrameCapital(); ZoomTo(9.0f); GrantProject(FindProjectByName("Wolf Companions")); GrantProject(FindProjectByName("Travois & Sledges")); _session!.SetPaused(false); _session.SetSpeedIndex(1); }, 3.0f);
                Step(() => { _target = (Vector3)_visualRenderer!.Call("dog_focus"); ZoomTo(1.7f); _session!.SetPaused(false); _session.SetSpeedIndex(1); }, 0.5f);
                for (int i = 0; i < 5; i++)
                {
                    int n = i;
                    Step(() => _target = (Vector3)_visualRenderer!.Call("dog_focus"), 1.2f);
                    Shot($"dogs-village-{n}");
                    Step(() => { }, 2.5f);
                }
                Step(() => { _target = (Vector3)_visualRenderer!.Call("haul_focus"); ZoomTo(1.7f); }, 0.5f);
                for (int i = 0; i < 5; i++)
                {
                    int n = i;
                    Step(() => { _target = (Vector3)_visualRenderer!.Call("haul_focus"); }, 1.2f);
                    Shot($"dogs-haul-{n}");
                    Step(() => { }, 2.5f);
                }
                break;
            case "looks":
                // --start-minute=30 --viewer=-1 --looks-grant: give every civilization the projects of the first three ages (but the
                // keystones, which end the match), let them settle in at speed, then tour what the looks leave on the map: a village with
                // its temple and chief's hall, the people, an ard team and the resting fields, a cart on its trail, the ships, a chariot.
                // Without --looks-grant the tour shows whatever the civilizations have learned by themselves; --looks-debug forces every
                // look on instead. The match has no year cap (it ends only by a keystone clause).
                if (HasArgument("--looks-grant"))
                {
                    Step(() =>
                    {
                        for (int civ = 0; civ < 4; civ++)
                            foreach (var def in _catalog!.Projects)
                                if (def.Numeric && def.Era <= 3 && !def.Id.StartsWith("KEY-", StringComparison.Ordinal))
                                    _session!.Queue(new Command(_session.Tick, (byte)civ, CommandKind.CompleteProject, def.Index, 0, 0));
                        _session!.SetPaused(false);
                        _session.SetSpeedIndex(3);
                    }, 100.0f);
                }
                void Look(string focus, float zoom, string? kind = null)
                {
                    Vector3 at = kind is null ? (Vector3)_visualRenderer!.Call(focus) : (Vector3)_visualRenderer!.Call(focus, kind);
                    if (at != Vector3.Zero) { _target = at; ZoomTo(zoom); UpdateCamera(); }
                }
                Step(() =>
                {
                    if (_hudLayer is not null) _hudLayer.Visible = false;
                    if (_scrimLayer is not null) _scrimLayer.Visible = false;
                    _visualRenderer!.Call("lock_season", 0);
                    _session!.SetPaused(false);
                    _session.SetSpeedIndex(1);
                    FrameCapital();
                    Look("landmark_focus", 5.0f, "temple");
                }, 3.0f);
                Shot("looks-village");
                Step(() => ZoomTo(3.0f), 1.2f);
                Shot("looks-village-close");
                Step(() => Look("landmark_focus", 2.0f, "chiefhall"), 1.2f);
                Shot("looks-hall");
                for (int i = 0; i < 4; i++)
                {
                    int n = i;
                    Step(() => Look("team_focus", 1.7f), 1.0f);
                    Shot($"looks-ard-{n}");
                    Step(() => { }, 3.0f);
                }
                Step(() => Look("graze_focus", 2.4f), 1.0f);
                Shot("looks-fallow");
                for (int i = 0; i < 3; i++)
                {
                    int n = i;
                    Step(() => Look("cart_focus", 1.7f), 1.0f);
                    Shot($"looks-cart-{n}");
                    Step(() => { }, 3.0f);
                }
                Step(() => Look("boat_focus", 1.8f), 1.0f);
                Shot("looks-boat");
                Step(() => Look("chariot_focus", 1.7f), 1.0f);
                Shot("looks-chariot");
                Step(() => Look("knight_focus", 1.7f), 1.0f);
                Shot("looks-knight");
                Step(() => Look("gunner_focus", 1.7f), 1.0f);
                Shot("looks-gunner");
                Step(() => Look("landmark_focus", 12.0f, "temple"), 1.2f);
                Shot("looks-wide");
                break;
            case "ziggurat":
                // --start-minute=30 --viewer=-1 --dev-ziggurat=0..4 (debug builds; 1 to 3 = the stages of a ziggurat going up, 4 = built):
                // the BLD-08 ziggurat in its city, from afar, close up, then a few moments of the procession or the carriers.
                Step(() =>
                {
                    if (_hudLayer is not null) _hudLayer.Visible = false;
                    if (_scrimLayer is not null) _scrimLayer.Visible = false;
                    _visualRenderer!.Call("lock_season", 0);
                    _session!.SetPaused(false);
                    _session.SetSpeedIndex(1);
                    FrameCapital();
                }, 3.0f);
                void ZigLook(float zoom)
                {
                    Vector3 at = (Vector3)_visualRenderer!.Call("landmark_focus", "ziggurat");
                    if (at != Vector3.Zero) { _target = at; ZoomTo(zoom); UpdateCamera(); }
                }
                Step(() => ZigLook(8.0f), 1.5f);
                Shot("ziggurat-wide");
                Step(() => ZigLook(3.6f), 1.2f);
                Shot("ziggurat-village");
                for (int i = 0; i < 6; i++)
                {
                    int n = i;
                    Step(() => ZigLook(2.2f), 1.0f);
                    Shot($"ziggurat-close-{n}");
                    Step(() => { }, 2.2f);
                }
                break;
            case "civic":
                // --start-minute=30 --viewer=-1 --dev-temple=1 [--focus=temple_built] (debug builds): a built civic building in its town, from afar and close up
                Step(() =>
                {
                    if (_hudLayer is not null) _hudLayer.Visible = false;
                    if (_scrimLayer is not null) _scrimLayer.Visible = false;
                    _visualRenderer!.Call("lock_season", 0);
                    _session!.SetPaused(true);
                    FrameCapital();
                }, 8.0f);
                string civicFocus = ArgumentValue("--focus=") ?? "temple_built";
                foreach (var (civicShot, civicZoom) in new[] { ("wide", 8.0f), ("village", 4.0f), ("close", 2.7f) })
                {
                    float zoom = civicZoom;
                    string shot = civicShot;
                    Step(() =>
                    {
                        Vector3 at = (Vector3)_visualRenderer!.Call("landmark_focus", civicFocus);
                        if (at != Vector3.Zero) { _target = at; ZoomTo(zoom); UpdateCamera(); }
                    }, 1.2f);
                    Shot($"civic-{shot}");
                }
                break;
            case "leanto-village":
                // --start-minute=30 --viewer=-1 --dev-leanto=N (debug builds): the capital as a camp of lean-tos, from afar and close up
                Step(() =>
                {
                    if (_hudLayer is not null) _hudLayer.Visible = false;
                    if (_scrimLayer is not null) _scrimLayer.Visible = false;
                    _visualRenderer!.Call("lock_season", 0);
                    _session!.SetPaused(true);
                    FrameCapital();
                }, 2.0f);
                foreach (var (leantoShot, leantoZoom) in new[] { ("wide", 7.0f), ("village", 4.0f), ("close", 2.7f) })
                {
                    float zoom = leantoZoom;
                    string shot = leantoShot;
                    Step(() => { FrameCapital(); ZoomTo(zoom); UpdateCamera(); }, 1.2f);
                    Shot($"leanto-{shot}");
                }
                break;
            case "buildings-gallery":
                // every building and village prop at village scale, one row per shot (rows are laid out in LowPoly3DView.show_buildings_gallery)
                Vector3 buildingsOrigin = Vector3.Zero;
                Step(() =>
                {
                    if (_hudLayer is not null) _hudLayer.Visible = false;
                    if (_scrimLayer is not null) _scrimLayer.Visible = false;
                    _visualRenderer!.Call("lock_season", 0);
                    _session!.SetPaused(true);
                    FrameCapital();
                }, 1.5f);
                Step(() => buildingsOrigin = (Vector3)_visualRenderer!.Call("show_buildings_gallery"), 1.0f);
                // --rows=dwellings,yard limits the tour to those rows (names below)
                string[]? onlyRows = ArgumentValue("--rows=")?.Split(',');
                foreach (var (rowName, row) in new[]
                {
                    ("dwellings", 0), ("yard", 1), ("defense-land", 2), ("decor-1", 3), ("decor-2", 4), ("decor-3", 5), ("landmarks", 6), ("civic", 7),
                })
                {
                    if (onlyRows is not null && Array.IndexOf(onlyRows, rowName) < 0) continue;
                    string label = rowName;
                    float z = 4.2f - 1.4f * row;
                    foreach (var (half, dx) in new[] { ("a", -1.5f), ("b", 0.0f), ("c", 1.5f) })
                    {
                        string side = half;
                        float x = dx;
                        Step(() =>
                        {
                            _yaw = _yawTarget = Mathf.DegToRad(0.0f);
                            _pitch = Mathf.DegToRad(40.0f);
                            _target = new Vector3(buildingsOrigin.X + x, buildingsOrigin.Y, buildingsOrigin.Z + z - 0.05f);
                            ZoomTo(2.7f);
                            UpdateCamera();
                        }, 1.0f);
                        Shot($"buildings-{label}-{side}");
                    }
                }
                break;
            case "looks-gallery":
                // lays the meshes of the looks projects out in rows on a stage above the map and photographs them row by row
                Vector3 galleryOrigin = Vector3.Zero;
                Step(() =>
                {
                    if (_hudLayer is not null) _hudLayer.Visible = false;
                    if (_scrimLayer is not null) _scrimLayer.Visible = false;
                    _visualRenderer!.Call("lock_season", 0);
                    _session!.SetPaused(true);
                    FrameCapital();
                }, 1.5f);
                Step(() =>
                {
                    Vector3 at = (Vector3)_visualRenderer!.Call("show_gallery");
                    galleryOrigin = at;
                    _target = at;
                    _yaw = _yawTarget = Mathf.DegToRad(0.0f);
                    _pitch = Mathf.DegToRad(52.0f);
                    ZoomTo(9.0f);
                    UpdateCamera();
                }, 1.5f);
                Shot("gallery-all");
                // (name, x, z across the stage, zoom): the rows are laid out in LowPoly3DView.show_gallery
                foreach (var (item, dx, dz, zoom) in new[]
                {
                    ("people", 0.0f, 2.8f, 2.7f), ("temple", -1.25f, 1.5f, 2.7f), ("chiefhall", -0.45f, 1.5f, 2.7f), ("wool-chariot", 0.5f, 1.5f, 2.7f),
                    ("ships", 0.25f, 0.3f, 2.7f), ("raider", 1.1f, 0.3f, 2.7f), ("ard", -0.65f, -0.9f, 2.7f), ("cart", 0.6f, -0.9f, 2.7f),
                    ("fields", 0.0f, -2.3f, 3.6f),
                })
                {
                    string itemName = item;
                    float x = dx, z = dz, zm = zoom;
                    Step(() =>
                    {
                        _pitch = Mathf.DegToRad(itemName == "fields" ? 55.0f : 38.0f);
                        _target = new Vector3(galleryOrigin.X + x, galleryOrigin.Y, galleryOrigin.Z + z);
                        ZoomTo(zm);
                        UpdateCamera();
                    }, 1.4f);
                    Shot($"gallery-{itemName}");
                }
                break;
            case "iron-gallery":
                // the Iron Age's new meshes beside their older versions on a stage above the map (LowPoly3DView.show_iron_gallery): tool heads from
                // bronze to steel and the scythe, tiled and thatched houses, ard and mouldboard teams and fields
                Vector3 ironOrigin = Vector3.Zero;
                Step(() =>
                {
                    if (_hudLayer is not null) _hudLayer.Visible = false;
                    if (_scrimLayer is not null) _scrimLayer.Visible = false;
                    _visualRenderer!.Call("lock_season", 0);
                    _session!.SetPaused(true);
                    FrameCapital(true);
                }, 1.5f);
                Step(() =>
                {
                    ironOrigin = (Vector3)_visualRenderer!.Call("show_iron_gallery");
                    _moveAnimating = false;
                    _target = ironOrigin;
                    _yaw = _yawTarget = Mathf.DegToRad(0.0f);
                    _pitch = Mathf.DegToRad(52.0f);
                    ZoomTo(9.0f);
                    UpdateCamera();
                }, 1.5f);
                Shot("iron-all");
                foreach (var (item, dx, dz, zoom) in new[]
                {
                    ("tools", 0.0f, 2.6f, 2.2f), ("tools-close", -0.9f, 2.6f, 1.2f), ("tools-close-b", 0.9f, 2.6f, 1.2f),
                    ("houses", 0.0f, 1.2f, 2.7f), ("teams", 0.0f, -0.1f, 2.7f), ("fields", 0.0f, -1.7f, 3.6f),
                    ("walls", 0.0f, -3.0f, 2.6f), ("castles", 0.0f, -4.6f, 4.2f), ("travel", 0.0f, -6.4f, 3.4f), ("war", 0.0f, -8.0f, 3.2f), ("works", 0.0f, -9.6f, 3.0f), ("sites", 0.0f, -11.2f, 3.0f), ("wonders", 0.0f, -13.2f, 3.6f), ("rule", 0.0f, -15.0f, 3.0f), ("trades", 0.0f, -16.8f, 3.4f), ("ships", 0.0f, -18.6f, 3.0f), ("props", 0.0f, -20.4f, 3.6f),
                })
                {
                    string itemName = item;
                    float x = dx, z = dz, zm = zoom;
                    Step(() =>
                    {
                        _pitch = Mathf.DegToRad(itemName == "fields" ? 55.0f : 38.0f);
                        _moveAnimating = false;
                        _target = new Vector3(ironOrigin.X + x, ironOrigin.Y, ironOrigin.Z + z);
                        ZoomTo(zm);
                        UpdateCamera();
                    }, 3.0f);
                    Shot($"iron-{itemName}");
                }
                break;
            case "fief-gallery":
                // the Faith & Fief meshes (docs/MVP/32) on a stage above the map (LowPoly3DView.show_fief_gallery): windmill and blast furnace, monastery,
                // concentric castle, Gothic Cathedral, each in its states and stages
                Vector3 fiefOrigin = Vector3.Zero;
                Step(() =>
                {
                    if (_hudLayer is not null) _hudLayer.Visible = false;
                    if (_scrimLayer is not null) _scrimLayer.Visible = false;
                    _visualRenderer!.Call("lock_season", 0);
                    _session!.SetPaused(true);
                    FrameCapital(true);
                }, 1.5f);
                Step(() =>
                {
                    fiefOrigin = (Vector3)_visualRenderer!.Call("show_fief_gallery");
                    _moveAnimating = false;
                    _target = fiefOrigin;
                    _yaw = _yawTarget = Mathf.DegToRad(0.0f);
                    _pitch = Mathf.DegToRad(52.0f);
                    ZoomTo(9.0f);
                    UpdateCamera();
                }, 1.5f);
                Shot("fief-all");
                foreach (var (item, dx, dz, zoom, pitchDeg, yawDeg) in new[]
                {
                    // rows: z 2.4 power (windmill x -1.2 / -0.6, furnaces 0.15 / 1.05), 0.2 monastery, -2.2 castles (x -2.5 .. 2.5), -5.2 cathedrals (x -1.8 .. 1.8)
                    ("power", 0.0f, 2.4f, 3.4f, 38.0f, 0.0f), ("windmill", -0.9f, 2.4f, 1.6f, 26.0f, 0.0f), ("windmill-side", -0.9f, 2.4f, 1.6f, 26.0f, 70.0f),
                    ("furnace", 0.6f, 2.4f, 1.9f, 30.0f, 0.0f), ("furnace-back", 0.6f, 2.4f, 1.9f, 34.0f, 150.0f),
                    ("monastery", 0.0f, 0.2f, 3.4f, 40.0f, 0.0f), ("monastery-close", -0.55f, 0.2f, 1.9f, 36.0f, 0.0f), ("monastery-idle", 0.45f, 0.2f, 1.9f, 36.0f, 0.0f),
                    ("monastery-back", -0.55f, 0.2f, 2.0f, 36.0f, 160.0f),
                    ("castle", 0.0f, -2.2f, 5.2f, 40.0f, 0.0f), ("castle-close", 1.25f, -2.2f, 2.2f, 34.0f, 0.0f), ("castle-idle", 2.5f, -2.2f, 2.2f, 34.0f, 0.0f),
                    ("castle-back", 1.25f, -2.2f, 2.2f, 34.0f, 160.0f),
                    ("fields", 0.0f, -8.0f, 4.4f, 50.0f, 0.0f), ("fields-close", 0.55f, -8.0f, 2.0f, 46.0f, 0.0f), ("fields-low", 0.55f, -8.0f, 1.8f, 24.0f, 0.0f),
                    ("cogs", 0.0f, -10.4f, 2.8f, 34.0f, 0.0f), ("cog-front", 0.0f, -10.4f, 1.5f, 28.0f, 0.0f), ("cog-side", 0.0f, -10.4f, 1.5f, 28.0f, 90.0f), ("cog-stern", 0.0f, -10.4f, 1.5f, 30.0f, 200.0f),
                    ("civic", 0.0f, -12.8f, 3.6f, 40.0f, 0.0f), ("civic-uni", -1.35f, -12.8f, 2.2f, 32.0f, 0.0f), ("civic-uni-side", -1.35f, -12.8f, 2.2f, 32.0f, 60.0f),
                    ("civic-small", 0.9f, -12.8f, 2.0f, 30.0f, 0.0f), ("civic-small-side", 0.9f, -12.8f, 2.0f, 30.0f, 50.0f),
                    ("industry", 0.0f, -15.0f, 3.6f, 40.0f, 0.0f), ("industry-saw", 0.0f, -15.0f, 2.4f, 34.0f, 25.0f), ("industry-powder", 1.3f, -15.0f, 2.2f, 32.0f, 25.0f),
                    ("works", 0.0f, -17.2f, 3.4f, 38.0f, 0.0f), ("works-a", -0.8f, -17.2f, 2.2f, 30.0f, 0.0f), ("works-b", 0.8f, -17.2f, 2.2f, 30.0f, 0.0f),
                    ("people", 0.0f, 9.4f, 2.8f, 34.0f, 0.0f), ("people-close", -0.3f, 9.4f, 2.7f, 24.0f, 0.0f), ("people-side", -0.3f, 9.4f, 2.7f, 24.0f, 70.0f),
                    ("levy", 0.0f, -21.6f, 2.8f, 34.0f, 0.0f), ("levy-close", -0.1f, -21.6f, 2.7f, 24.0f, 0.0f), ("levy-side", -0.1f, -21.6f, 2.7f, 24.0f, 70.0f),
                    ("levy-back", -0.1f, -21.6f, 2.7f, 26.0f, 160.0f),
                    ("drilled", 0.0f, -23.8f, 2.8f, 34.0f, 0.0f), ("drilled-close", -0.1f, -23.8f, 2.7f, 24.0f, 0.0f), ("drilled-side", -0.1f, -23.8f, 2.7f, 24.0f, 70.0f),
                    ("drilled-back", -0.1f, -23.8f, 2.7f, 26.0f, 160.0f),
                    ("cathedral", 0.0f, -5.2f, 4.2f, 36.0f, 0.0f), ("cathedral-front", 1.8f, -5.0f, 2.1f, 20.0f, 0.0f),
                    ("cathedral-side", 1.8f, -5.2f, 2.1f, 26.0f, 65.0f), ("cathedral-back", 1.8f, -5.2f, 2.1f, 30.0f, 155.0f), ("cathedral-stages", -0.6f, -5.2f, 2.6f, 30.0f, 25.0f),
                })
                {
                    string itemName = item;
                    // --fief-only=fields,cog : photograph only the shots whose name starts with one of these (a short run, for a busy machine)
                    string? fiefOnly = ArgumentValue("--fief-only=");
                    if (fiefOnly is not null && !Array.Exists(fiefOnly.Split(','), o => itemName.StartsWith(o))) continue;
                    float x = dx, z = dz, zm = zoom, pitch = pitchDeg, yaw = yawDeg;
                    Step(() =>
                    {
                        _pitch = Mathf.DegToRad(pitch);
                        _yaw = _yawTarget = Mathf.DegToRad(yaw);
                        _moveAnimating = false;
                        _target = new Vector3(fiefOrigin.X + x, fiefOrigin.Y, fiefOrigin.Z + z);
                        ZoomTo(zm);
                        UpdateCamera();
                    }, 3.0f);
                    Shot($"fief-{itemName}");
                }
                break;
            case "industry-gallery":
                // the Industry meshes (docs/MVP/46) on a stage above the map (LowPoly3DView.show_industry_gallery): rows z 2.4 engine and mill, -0.6 converter and generator,
                // -3.6 gasworks and waterworks, -6.6 polytechnic and museum, -9.6 terrace, placard, hands and the factory for scale; each in its working and idle state
                Vector3 indOrigin = Vector3.Zero;
                Step(() =>
                {
                    if (_hudLayer is not null) _hudLayer.Visible = false;
                    if (_scrimLayer is not null) _scrimLayer.Visible = false;
                    _visualRenderer!.Call("lock_season", 0);
                    _session!.SetPaused(true);
                    FrameCapital(true);
                }, 1.5f);
                Step(() =>
                {
                    indOrigin = (Vector3)_visualRenderer!.Call("show_industry_gallery");
                    _moveAnimating = false;
                    _target = indOrigin;
                    _yaw = _yawTarget = Mathf.DegToRad(0.0f);
                    _pitch = Mathf.DegToRad(52.0f);
                    ZoomTo(11.0f);
                    UpdateCamera();
                }, 1.5f);
                Shot("ind-all");
                foreach (var (item, dx, dz, zoom, pitchDeg, yawDeg) in new[]
                {
                    ("engine", -1.15f, 2.4f, 2.0f, 28.0f, 0.0f), ("engine-side", -1.15f, 2.4f, 2.0f, 28.0f, 60.0f), ("engine-back", -1.15f, 2.4f, 2.0f, 30.0f, 150.0f),
                    ("mill", 0.8f, 2.4f, 2.1f, 30.0f, 0.0f), ("mill-side", 0.8f, 2.4f, 2.1f, 30.0f, 60.0f), ("mill-back", 0.8f, 2.4f, 2.1f, 32.0f, 150.0f),
                    ("converter", -1.15f, -0.6f, 2.0f, 28.0f, 0.0f), ("converter-side", -1.15f, -0.6f, 2.0f, 28.0f, 70.0f),
                    ("generator", 0.8f, -0.6f, 2.1f, 30.0f, 0.0f), ("generator-side", 0.8f, -0.6f, 2.1f, 30.0f, 60.0f),
                    ("gas", -1.2f, -3.6f, 2.1f, 30.0f, 0.0f), ("gas-side", -1.2f, -3.6f, 2.1f, 30.0f, 60.0f),
                    ("water", 0.8f, -3.6f, 2.0f, 28.0f, 0.0f), ("water-side", 0.8f, -3.6f, 2.0f, 28.0f, 60.0f),
                    ("poly", -1.15f, -6.6f, 2.0f, 28.0f, 0.0f), ("poly-side", -1.15f, -6.6f, 2.0f, 28.0f, 60.0f),
                    ("museum", 0.7f, -6.6f, 2.0f, 28.0f, 0.0f), ("museum-side", 0.7f, -6.6f, 2.0f, 28.0f, 60.0f),
                    ("terrace", -1.5f, -9.6f, 2.1f, 30.0f, 0.0f), ("terrace-side", -1.5f, -9.6f, 2.1f, 28.0f, 70.0f),
                    ("sewer", -0.85f, -9.6f, 1.3f, 26.0f, 0.0f), ("sewer-side", -0.85f, -9.6f, 1.3f, 24.0f, 50.0f), ("strike", -0.3f, -9.6f, 1.2f, 24.0f, 0.0f), ("factory", 0.7f, -9.6f, 2.0f, 30.0f, 0.0f),
                    ("land", 0.0f, -12.6f, 2.6f, 32.0f, 0.0f), ("land-loco", -1.5f, -12.6f, 1.2f, 22.0f, 0.0f), ("land-loco-side", -1.5f, -12.6f, 1.2f, 20.0f, 70.0f), ("land-track", 0.2f, -12.6f, 1.2f, 26.0f, 0.0f), ("land-wire", 1.1f, -12.6f, 1.3f, 24.0f, 40.0f),
                    ("sea", 0.0f, 5.6f, 3.6f, 34.0f, 0.0f), ("sea-steam", -2.0f, 5.6f, 1.5f, 26.0f, 70.0f), ("sea-steam-front", -2.0f, 5.6f, 1.5f, 28.0f, 20.0f), ("sea-iron", -1.25f, 5.6f, 1.5f, 28.0f, 60.0f),
                    ("sea-coal", 0.55f, 5.6f, 1.8f, 30.0f, 0.0f), ("sea-cable", 1.3f, 5.6f, 1.7f, 30.0f, 0.0f), ("sea-battery", 2.0f, 5.6f, 1.8f, 30.0f, 0.0f),
                    ("lane", 8.2f, 10.8f, 3.2f, 38.0f, 0.0f), ("lane-close", 8.6f, 11.0f, 1.3f, 26.0f, 40.0f),
                    ("flame", -1.2f, -0.6f, 0.9f, 20.0f, 0.0f), ("haze", 0.0f, 0.6f, 6.0f, 45.0f, 0.0f), ("hall", 0.0f, 9.4f, 5.0f, 40.0f, 0.0f), ("hall-4", 1.65f, 9.4f, 2.4f, 30.0f, 0.0f), ("hall-4-side", 1.65f, 9.4f, 2.4f, 30.0f, 55.0f), ("hall-3", 0.55f, 9.4f, 2.4f, 30.0f, 0.0f),
                    ("hall-2", -0.55f, 9.4f, 2.4f, 30.0f, 0.0f), ("hall-1", -1.65f, 9.4f, 2.4f, 30.0f, 0.0f),
                })
                {
                    string itemName = item;
                    string? indOnly = ArgumentValue("--industry-only=");
                    if (indOnly is not null && !Array.Exists(indOnly.Split(','), o => itemName.StartsWith(o))) continue;
                    float x = dx, z = dz, zm = zoom, pitch = pitchDeg, yaw = yawDeg;
                    Step(() =>
                    {
                        _pitch = Mathf.DegToRad(pitch);
                        _yaw = _yawTarget = Mathf.DegToRad(yaw);
                        _moveAnimating = false;
                        _target = new Vector3(indOrigin.X + x, indOrigin.Y, indOrigin.Z + z);
                        ZoomTo(zm);
                        UpdateCamera();
                    }, 3.5f);
                    Step(() => GD.Print($"SCN {itemName} target={_target} yaw={_yaw} zoom={_zoom} pitch={_pitch} animating={_moveAnimating}"));
                    Shot($"ind-{itemName}");
                }
                break;
            case "modern-gallery":
                // the Modern meshes (docs/MVP/47) on a stage above the map (LowPoly3DView.show_modern_gallery), light only: rows z 2.4 the nine era type signs (x -1.6 .. 1.6 in steps of 0.4),
                // -0.6 a generator house and a terrace block, two adults, three small signs at building size, then the slice-1 rows (below); --modern-only=sign,scale,power,oil,dam,road,city,sky,suburb,assembly,lab,hospital,studio,mast,voice,air,works,pit,fert,cold,heavy,alu,arc,freighter,tractor,folk,war,reactor,enrich,radar,tank,bomber,trench,office,scrubber,badges,pennant,crater,flash,rocket,trail,pad,props,billboard,cinema,dish,pens,plywood,plastics,suits,overalls filters the shots by name prefix.
                // Later slices append their rows to the stage and their shots here (docs/MVP/47 §9).
                Vector3 modOrigin = Vector3.Zero;
                Step(() =>
                {
                    if (_hudLayer is not null) _hudLayer.Visible = false;
                    if (_scrimLayer is not null) _scrimLayer.Visible = false;
                    _visualRenderer!.Call("lock_season", 0);
                    _session!.SetPaused(true);
                    FrameCapital(true);
                }, 1.5f);
                Step(() =>
                {
                    modOrigin = (Vector3)_visualRenderer!.Call("show_modern_gallery");
                    if (HasArgument("--modern-night")) _visualRenderer!.Call("set_dev_night", true);   // the Modern night look: lit windows, the mast's lamp and rings, the city glows
                    _moveAnimating = false;
                    _target = modOrigin + new Vector3(0.0f, 0.0f, 0.9f);   // the sign row (z 2.4) and the scale row (z -0.6) both in frame
                    _yaw = _yawTarget = Mathf.DegToRad(0.0f);
                    _pitch = Mathf.DegToRad(52.0f);
                    ZoomTo(10.0f);
                    UpdateCamera();
                }, 1.5f);
                Shot("mod-all");
                foreach (var (item, dx, dz, zoom, pitchDeg, yawDeg) in new[]
                {
                    ("signs", 0.0f, 2.4f, 3.4f, 24.0f, 0.0f),
                    ("sign-bolt", -1.6f, 2.4f, 1.0f, 18.0f, 0.0f), ("sign-drop", -1.2f, 2.4f, 1.0f, 18.0f, 0.0f), ("sign-tower", -0.8f, 2.4f, 1.0f, 18.0f, 0.0f),
                    ("sign-wing", -0.4f, 2.4f, 1.0f, 18.0f, 0.0f), ("sign-wave", 0.0f, 2.4f, 1.0f, 18.0f, 0.0f), ("sign-atom", 0.4f, 2.4f, 1.0f, 18.0f, 0.0f),
                    ("sign-arrow", 0.8f, 2.4f, 1.0f, 18.0f, 0.0f), ("sign-flask", 1.2f, 2.4f, 1.0f, 18.0f, 0.0f), ("sign-cross", 1.6f, 2.4f, 1.0f, 18.0f, 0.0f),
                    ("scale", 0.0f, -0.6f, 3.0f, 30.0f, 0.0f), ("scale-side", 0.0f, -0.6f, 3.0f, 30.0f, 60.0f),
                    // slice 1 (docs/MVP/47 §9): row z -3.6 the power stations (coal x -1.45, idle -0.7; oil 0.05, idle 0.8), a pylon span 1.325, the substation 1.65;
                    // z -6.6 the oil well (-1.025), parked (-0.475), the refinery (0.175) and idle (0.925); z -9.6 the dam running (-0.65) and dry (0.65) with their lakes; z -12.6 the highway (x -0.7) and its traffic
                    ("power", 0.0f, -3.6f, 3.2f, 32.0f, 0.0f), ("power-coal", -1.45f, -3.6f, 1.9f, 28.0f, 0.0f), ("power-coal-side", -1.45f, -3.6f, 1.9f, 28.0f, 60.0f), ("power-coal-back", -1.45f, -3.6f, 1.9f, 30.0f, 150.0f),
                    ("power-idle", -0.7f, -3.6f, 1.9f, 28.0f, 0.0f), ("power-oil", 0.05f, -3.6f, 1.9f, 28.0f, 0.0f), ("power-oil-side", 0.05f, -3.6f, 1.9f, 28.0f, 60.0f), ("power-oil-idle", 0.8f, -3.6f, 1.9f, 28.0f, 0.0f),
                    ("grid", 1.5f, -3.6f, 1.7f, 24.0f, 40.0f), ("grid-side", 1.3f, -3.6f, 1.5f, 20.0f, 80.0f),
                    ("oil", 0.0f, -6.6f, 3.0f, 32.0f, 0.0f), ("oil-well", -1.025f, -6.6f, 1.5f, 26.0f, 0.0f), ("oil-well-side", -1.025f, -6.6f, 1.5f, 24.0f, 70.0f), ("oil-well-idle", -0.475f, -6.6f, 1.5f, 26.0f, 0.0f),
                    ("refinery", 0.175f, -6.6f, 2.2f, 30.0f, 0.0f), ("refinery-side", 0.175f, -6.6f, 2.2f, 30.0f, 60.0f), ("refinery-back", 0.175f, -6.6f, 2.2f, 32.0f, 150.0f), ("refinery-idle", 0.925f, -6.6f, 2.2f, 30.0f, 0.0f),
                    ("dam", 0.0f, -9.9f, 3.4f, 36.0f, 0.0f), ("dam-run", -0.65f, -9.9f, 2.4f, 30.0f, 0.0f), ("dam-back", -0.65f, -9.9f, 2.4f, 30.0f, 150.0f), ("dam-dry", 0.65f, -9.9f, 2.4f, 30.0f, 0.0f),
                    ("road", 0.0f, -12.6f, 2.6f, 34.0f, 0.0f), ("road-close", -0.7f, -12.6f, 1.3f, 26.0f, 35.0f), ("road-top", -0.7f, -12.6f, 1.8f, 70.0f, 0.0f),
                    // slice 2 (docs/MVP/47 §9): row z 5.6 the skyscraper blocks (x -1.85, -1.25, -0.65), the suburb (0.05), the assembly hall (0.8) and idle (1.6); z 9.4 the laboratory (-1.45) and idle (-0.95),
                    // the hospital (-0.4), the studio (0.07) and idle (0.45), the mast (0.76) and idle (0.99); z 13.0 the airfield (-1.0) and idle (0.0), the aircraft (0.7, 1.1) and an adult (1.45); the air route is at z 11.9
                    ("city", 0.0f, 5.6f, 3.4f, 34.0f, 0.0f), ("sky-1", -1.85f, 5.6f, 1.7f, 26.0f, 0.0f), ("sky-2", -1.25f, 5.6f, 1.7f, 26.0f, 0.0f), ("sky-3", -0.65f, 5.6f, 1.7f, 26.0f, 0.0f), ("sky-3-side", -0.65f, 5.6f, 1.7f, 26.0f, 60.0f),
                    ("suburb", 0.05f, 5.6f, 1.8f, 38.0f, 0.0f), ("suburb-low", 0.05f, 5.6f, 1.6f, 24.0f, 30.0f), ("assembly", 0.8f, 5.6f, 2.0f, 30.0f, 0.0f), ("assembly-side", 0.8f, 5.6f, 2.0f, 30.0f, 60.0f), ("assembly-idle", 1.6f, 5.6f, 2.0f, 30.0f, 0.0f),
                    ("lab", -1.2f, 9.4f, 2.0f, 28.0f, 0.0f), ("lab-side", -1.45f, 9.4f, 1.9f, 26.0f, 60.0f), ("lab-idle", -0.95f, 9.4f, 2.0f, 28.0f, 0.0f), ("hospital", -0.4f, 9.4f, 1.8f, 28.0f, 0.0f), ("hospital-side", -0.4f, 9.4f, 1.8f, 28.0f, 60.0f),
                    ("studio", 0.26f, 9.4f, 1.7f, 28.0f, 0.0f), ("studio-side", 0.07f, 9.4f, 1.6f, 26.0f, 60.0f), ("mast", 0.88f, 9.4f, 1.6f, 20.0f, 0.0f), ("mast-top", 0.88f, 9.4f, 1.0f, 12.0f, 20.0f),
                    ("voice", 0.0f, 9.4f, 3.6f, 32.0f, 0.0f), ("air", 0.0f, 13.0f, 3.4f, 34.0f, 0.0f), ("air-field", -1.0f, 13.0f, 2.4f, 30.0f, 0.0f), ("air-field-side", -1.0f, 13.0f, 2.4f, 28.0f, 60.0f), ("air-idle", 0.0f, 13.0f, 2.4f, 30.0f, 0.0f),
                    ("air-craft", 0.9f, 13.0f, 1.0f, 22.0f, 40.0f), ("air-flight", 0.0f, 12.0f, 3.6f, 20.0f, 0.0f),
                    // the rest of slice 2: row z -15.6 the pit (x -1.65) and idle (-0.85), the fertilizer works (-0.125) and idle (0.525), the cold store (1.15) and idle (1.75);
                    // z -18.6 the aluminium works (-1.975) and idle (-1.225), the arc furnace (-0.525) and idle (0.125), the freighter (0.8), the tractor (1.3), two researchers (1.6, 1.9), two operators (2.2, 2.5)
                    ("works", 0.0f, -15.6f, 3.6f, 34.0f, 0.0f), ("pit", -1.25f, -15.6f, 2.2f, 36.0f, 0.0f), ("pit-low", -1.65f, -15.6f, 2.0f, 22.0f, 20.0f), ("pit-idle", -0.85f, -15.6f, 2.2f, 36.0f, 0.0f),
                    ("fert", -0.125f, -15.6f, 1.9f, 28.0f, 0.0f), ("fert-side", -0.125f, -15.6f, 1.9f, 28.0f, 60.0f), ("fert-idle", 0.525f, -15.6f, 1.9f, 28.0f, 0.0f),
                    ("cold", 1.15f, -15.6f, 1.9f, 28.0f, 0.0f), ("cold-side", 1.15f, -15.6f, 1.9f, 28.0f, 60.0f), ("cold-idle", 1.75f, -15.6f, 1.9f, 28.0f, 0.0f),
                    ("heavy", 0.0f, -18.6f, 3.8f, 34.0f, 0.0f), ("alu", -1.975f, -18.6f, 2.1f, 28.0f, 0.0f), ("alu-side", -1.975f, -18.6f, 2.1f, 28.0f, 60.0f), ("alu-idle", -1.225f, -18.6f, 2.1f, 28.0f, 0.0f),
                    ("arc", -0.525f, -18.6f, 1.9f, 28.0f, 0.0f), ("arc-side", -0.525f, -18.6f, 1.9f, 28.0f, 60.0f), ("arc-idle", 0.125f, -18.6f, 1.9f, 28.0f, 0.0f),
                    ("freighter", 0.8f, -18.6f, 2.2f, 30.0f, 0.0f), ("freighter-side", 0.8f, -18.6f, 2.2f, 24.0f, 80.0f), ("tractor", 1.3f, -18.6f, 0.9f, 22.0f, 40.0f),
                    ("folk", 2.05f, -18.6f, 1.1f, 14.0f, 0.0f),
                    // slice 3 (docs/MVP/47 §9): row z -21.6 the reactor (x -2.0), idle (-1.0), melted (0.0), the enrichment works as a rival sees it (1.1) and idle (1.85), as its owner sees it (2.6) and idle (3.35);
                    // z -24.6 the radar (-2.05) and idle (-1.75), the tank (-1.45), the bomber (-1.1), the trench (-0.75, three pieces), the office (-0.2) and idle (0.3), the scrubber (0.7);
                    // z -27.6 the badges (-1.4, -1.05, -0.7), the pennant (-0.45), the crater (-0.05), the flash (0.4), the rocket (0.7), the trail (1.1); z -31.0 the launch pad stages (-2.2, -1.1, 0, 1.1, and the launched pad 2.2)
                    // slice 4 (docs/MVP/47 §9): row z -34.4 the billboard (x -1.725) and idle (-1.425), the cinema (-1.05) and idle (-0.6), the dish (-0.15), the fish pens (0.475), the plywood (1.125) and plastics (1.625) yards;
                    // z -37.4 the suit (-0.75, -0.45), the overall (-0.15, 0.15), the researcher (0.45) and the operator (0.75)
                    ("props", 0.0f, -34.4f, 4.4f, 34.0f, 0.0f), ("billboard", -1.575f, -34.4f, 1.5f, 24.0f, 20.0f), ("billboard-idle", -1.425f, -34.4f, 1.5f, 24.0f, 20.0f), ("cinema", -1.05f, -34.4f, 1.7f, 26.0f, 0.0f), ("cinema-idle", -0.6f, -34.4f, 1.7f, 26.0f, 0.0f),
                    ("dish", -0.15f, -34.4f, 1.9f, 26.0f, 0.0f), ("pens", 0.475f, -34.4f, 2.2f, 34.0f, 0.0f), ("plywood", 1.125f, -34.4f, 1.9f, 34.0f, 0.0f), ("plastics", 1.625f, -34.4f, 1.9f, 34.0f, 0.0f),
                    ("suits", -0.3f, -37.4f, 1.4f, 14.0f, 0.0f), ("overalls", 0.0f, -37.4f, 1.2f, 14.0f, 0.0f),
                    ("war", 0.0f, -21.6f, 4.8f, 36.0f, 0.0f), ("reactor", -2.0f, -21.6f, 2.3f, 28.0f, 0.0f), ("reactor-side", -2.0f, -21.6f, 2.3f, 28.0f, 60.0f), ("reactor-idle", -1.0f, -21.6f, 2.3f, 28.0f, 0.0f), ("reactor-melted", 0.0f, -21.6f, 2.3f, 28.0f, 0.0f), ("reactor-melted-side", 0.0f, -21.6f, 2.3f, 28.0f, 60.0f),
                    ("enrich", 1.1f, -21.6f, 2.0f, 28.0f, 0.0f), ("enrich-own", 2.6f, -21.6f, 2.0f, 28.0f, 0.0f), ("enrich-own-side", 2.6f, -21.6f, 2.0f, 28.0f, 60.0f), ("enrich-idle", 1.85f, -21.6f, 2.0f, 28.0f, 0.0f),
                    ("radar", -1.9f, -24.6f, 1.5f, 26.0f, 0.0f), ("radar-side", -1.9f, -24.6f, 1.5f, 26.0f, 70.0f), ("tank", -1.45f, -24.6f, 0.9f, 24.0f, 30.0f), ("bomber", -1.1f, -24.6f, 1.1f, 24.0f, 30.0f),
                    ("trench", -0.75f, -24.6f, 1.2f, 40.0f, 0.0f), ("office", 0.05f, -24.6f, 1.9f, 28.0f, 0.0f), ("office-side", 0.05f, -24.6f, 1.9f, 28.0f, 60.0f), ("scrubber", 0.7f, -24.6f, 1.2f, 26.0f, 30.0f),
                    ("badges", -1.05f, -27.6f, 1.6f, 16.0f, 0.0f), ("pennant", -0.45f, -27.6f, 1.0f, 20.0f, 0.0f), ("crater", -0.05f, -27.6f, 1.4f, 40.0f, 0.0f), ("flash", 0.4f, -27.6f, 1.0f, 20.0f, 0.0f), ("rocket", 0.7f, -27.6f, 1.2f, 18.0f, 0.0f), ("trail", 1.1f, -27.6f, 1.4f, 24.0f, 40.0f),
                    ("pad", 0.0f, -31.0f, 5.6f, 40.0f, 0.0f), ("pad-1", -2.2f, -31.0f, 2.6f, 36.0f, 0.0f), ("pad-2", -1.1f, -31.0f, 2.6f, 36.0f, 0.0f), ("pad-3", 0.0f, -31.0f, 2.6f, 36.0f, 0.0f), ("pad-4", 1.1f, -31.0f, 2.6f, 36.0f, 0.0f), ("pad-4-side", 1.1f, -31.0f, 2.6f, 26.0f, 60.0f), ("pad-launched", 2.2f, -31.0f, 2.6f, 36.0f, 0.0f),
                })
                {
                    string itemName = item;
                    string? modOnly = ArgumentValue("--modern-only=");
                    if (modOnly is not null && !Array.Exists(modOnly.Split(','), o => itemName.StartsWith(o))) continue;
                    float x = dx, z = dz, zm = zoom, pitch = pitchDeg, yaw = yawDeg;
                    Step(() =>
                    {
                        _pitch = Mathf.DegToRad(pitch);
                        _yaw = _yawTarget = Mathf.DegToRad(yaw);
                        _moveAnimating = false;
                        _target = new Vector3(modOrigin.X + x, modOrigin.Y, modOrigin.Z + z);
                        ZoomTo(zm);
                        UpdateCamera();
                    }, 3.5f);
                    Step(() => GD.Print($"SCN {itemName} target={_target} yaw={_yaw} zoom={_zoom} pitch={_pitch} animating={_moveAnimating}"));
                    Shot($"mod-{itemName}");
                }
                break;
            case "modern-launch":
                // the owner's rocket launch (docs/MVP/47 §4.8, P2) over the launched pad in the Modern gallery: the rocket standing, the flame lit, the climb and the trail, held at fixed times of the run
                Vector3 launchOrigin = Vector3.Zero;
                Step(() =>
                {
                    if (_hudLayer is not null) _hudLayer.Visible = false;
                    if (_scrimLayer is not null) _scrimLayer.Visible = false;
                    _visualRenderer!.Call("lock_season", 0);
                    _session!.SetPaused(true);
                    FrameCapital(true);
                }, 1.5f);
                Step(() =>
                {
                    launchOrigin = (Vector3)_visualRenderer!.Call("show_modern_gallery");
                    _moveAnimating = false;
                    _target = new Vector3(launchOrigin.X + 2.2f, launchOrigin.Y + 0.5f, launchOrigin.Z - 31.0f);
                    _yaw = _yawTarget = Mathf.DegToRad(0.0f);
                    _pitch = Mathf.DegToRad(24.0f);
                    ZoomTo(3.4f);
                    UpdateCamera();
                }, 1.5f);
                foreach (var (lname, ltime, lzoom) in new[] { ("a-stand", 0.5f, 3.4f), ("b-flame", 2.6f, 3.4f), ("c-lift", 5.0f, 4.2f), ("d-climb", 7.5f, 6.0f), ("e-gone", 12.5f, 4.0f) })
                {
                    string ln = lname; float lt = ltime, lz = lzoom;
                    Step(() => { _visualRenderer!.Call("hold_modern_launch", lt); ZoomTo(lz); }, 1.4f);
                    Shot($"launch-{ln}");
                }
                Step(() => _visualRenderer!.Call("hold_modern_launch", -1.0f), 0.1f);
                break;
            case "modern-charter":
                // the Charter Moment (docs/MVP/47 §5.7, GOV-17): three Charters side by side with what each makes easier, costs, how others see it and what it does to the bomb; the Council's pick (--council=N, default 1)
                // is marked on its card. Shot as the Moment opens, then after the Ascendancy card is chosen, to show the map again.
                Step(() =>
                {
                    if (_helpModal is { Open: true })
                    {
                        CloseModal(_helpModal);
                        _helpOpen = false;
                    }
                    FrameCapital(true);
                }, 1.5f);
                Step(() =>
                {
                    int pick = ArgumentValue("--council=") is { } cv && int.TryParse(cv, out int cvi) ? cvi : 1;
                    ShowCharterMoment(pick, c => GD.Print($"CHARTER chosen {c}"));
                }, 1.6f);
                Shot("charter-moment");
                Step(() => ChooseCharter(2), 1.0f);
                Shot("charter-after");
                Step(() =>
                {
                    int civ = _current?.ViewerCiv ?? 0;
                    int tile = CharterCapitalTile(civ);
                    Vector3 capital = tile >= 0 && _current is not null
                        ? TileCenter(tile % _current.Width, tile / _current.Width)
                        : _target;
                    _visualRenderer?.Call("show_modern_world", capital, 60.0f, tile);
                    _pendingCouncilCharterPresentation = 2;
                    _pendingCouncilCharterCiv = civ;
                    TryPlayCouncilCharterPresentation();
                }, 0.1f);
                Shot("charter-seal");
                Step(() => { }, 1.8f);
                Shot("charter-capital");
                break;
            case "modern-gauge":
                // the climate gauge at three readings with the map's haze following it (docs/MVP/47 §5.6)
                Step(() => { FrameCapital(true); ZoomTo(9.0f); SetClimateGauge(true, 8.0f); }, 2.0f);
                Shot("gauge-low");
                Step(() => SetClimateGauge(true, 55.0f), 1.2f);
                Shot("gauge-mid");
                Step(() => SetClimateGauge(true, 92.0f), 1.2f);
                Shot("gauge-high");
                Step(() => SetClimateGauge(false, 0.0f), 0.4f);
                break;
            case "modern-world":
                // the Modern world layer over the capital's map (docs/MVP/47 §5, LowPoly3DView.show_modern_world): the soft-claim halo over a ring of rival tiles to the north-west, fallout and a replaying strike
                // to the east, Charter badges and a bloc pennant; --climate=NN sets the world tint (0 to 100, default 60). Shots at the world, town and tile zoom.
                Step(() =>
                {
                    if (_hudLayer is not null) _hudLayer.Visible = false;
                    if (_scrimLayer is not null) _scrimLayer.Visible = false;
                    _session!.SetPaused(true);
                    FrameCapital(true);
                }, 1.5f);
                Step(() =>
                {
                    float climate = ArgumentValue("--climate=") is { } cv && float.TryParse(cv, System.Globalization.CultureInfo.InvariantCulture, out float cvf) ? cvf : 60.0f;
                    _visualRenderer!.Call("show_modern_world", _target, climate);
                    _pitch = Mathf.DegToRad(50.0f);
                    ZoomTo(12.0f);
                    UpdateCamera();
                }, 2.0f);
                Shot("world-wide");
                Step(() => { _pitch = Mathf.DegToRad(46.0f); ZoomTo(7.0f); }, 1.8f);
                Shot("world-mid");
                foreach (var (wname, dx, dz, wzoom, wpitch, wyaw) in new[] { ("halo", -2.5f, -1.8f, 4.0f, 48.0f, 0.0f), ("fallout", 2.6f, 1.2f, 4.2f, 48.0f, 0.0f), ("badge", 0.0f, 0.0f, 2.6f, 30.0f, 0.0f) })
                {
                    string nm2 = wname; float x = dx, z = dz, zm = wzoom, pt = wpitch, yw = wyaw;
                    Step(() => { var origin = _target; _moveAnimating = false; _target = new Vector3(origin.X + x, origin.Y, origin.Z + z); _pitch = Mathf.DegToRad(pt); _yaw = _yawTarget = Mathf.DegToRad(yw); ZoomTo(zm); UpdateCamera(); }, 2.4f);
                    Shot($"world-{nm2}");
                    Step(() => { _target = _target - new Vector3(x, 0.0f, z); }, 0.1f);
                }
                Step(() => FrameCapital(true), 0.8f);
                Step(() => { _target += new Vector3(1.0f, 0.0f, 0.6f); _yaw = _yawTarget = Mathf.DegToRad(0.0f); _pitch = Mathf.DegToRad(40.0f); ZoomTo(6.5f); UpdateCamera(); }, 1.6f);
                foreach (var (sname, phase) in new[] { ("a-trail", 0.75f), ("b-flash", 1.8f), ("c-crater", 3.2f) })
                {
                    string sn = sname; float ph = phase;
                    Step(() => _visualRenderer!.Call("hold_modern_strike", ph), 0.8f);
                    Shot($"world-strike-{sn}");
                }
                Step(() => _visualRenderer!.Call("hold_modern_strike", -1.0f), 0.1f);
                break;
            case "discovery-gallery":
                // the Discovery meshes (docs/MVP/39) on a stage above the map (LowPoly3DView.show_discovery_gallery): coal mine, engine, factory, bastion fort,
                // ships, four-course fields and the state marks, each in its states and stages
                Vector3 discOrigin = Vector3.Zero;
                Step(() =>
                {
                    if (_hudLayer is not null) _hudLayer.Visible = false;
                    if (_scrimLayer is not null) _scrimLayer.Visible = false;
                    _visualRenderer!.Call("lock_season", 0);
                    _session!.SetPaused(true);
                    FrameCapital(true);
                }, 1.5f);
                Step(() =>
                {
                    discOrigin = (Vector3)_visualRenderer!.Call("show_discovery_gallery");
                    _moveAnimating = false;
                    _target = discOrigin;
                    _yaw = _yawTarget = Mathf.DegToRad(0.0f);
                    _pitch = Mathf.DegToRad(52.0f);
                    ZoomTo(9.0f);
                    UpdateCamera();
                }, 1.5f);
                Shot("disc-all");
                foreach (var (item, dx, dz, zoom, pitchDeg, yawDeg) in new[]
                {
                    // rows: z 2.4 coal mines (x -1.35 .. 1.35), 0.2 engines and factories, -2.2 bastions (x -2.0 .. 2.0), -5.2 ships, -8.0 fields, -10.4 marks
                    ("mine", 0.0f, 2.4f, 3.6f, 38.0f, 0.0f), ("mine-work", -1.4f, 2.4f, 1.8f, 30.0f, 0.0f), ("mine-work-side", -1.4f, 2.4f, 1.8f, 30.0f, 70.0f),
                    ("mine-idle", -0.45f, 2.4f, 1.8f, 30.0f, 0.0f), ("mine-flooded", 0.5f, 2.4f, 1.8f, 30.0f, 0.0f), ("mine-site", 1.45f, 2.4f, 1.8f, 30.0f, 0.0f),
                    ("works", 0.0f, 0.2f, 4.2f, 40.0f, 0.0f), ("engine", -1.6f, 0.2f, 1.7f, 28.0f, 0.0f), ("engine-side", -1.6f, 0.2f, 1.7f, 28.0f, 80.0f),
                    ("engine-idle", -0.65f, 0.2f, 1.7f, 28.0f, 0.0f), ("factory", 0.35f, 0.2f, 2.0f, 30.0f, 0.0f), ("factory-side", 0.35f, 0.2f, 2.0f, 32.0f, 60.0f),
                    ("factory-back", 0.35f, 0.2f, 2.0f, 32.0f, 160.0f), ("factory-cold", 1.4f, 0.2f, 2.0f, 30.0f, 0.0f), ("factory-site", 2.4f, 0.2f, 2.0f, 30.0f, 0.0f),
                    ("bastion", 0.0f, -2.2f, 5.0f, 44.0f, 0.0f), ("bastion-stages", -1.0f, -2.2f, 3.2f, 40.0f, 0.0f), ("bastion-done", 1.0f, -2.2f, 2.0f, 36.0f, 0.0f),
                    ("bastion-done-side", 1.0f, -2.2f, 2.0f, 36.0f, 60.0f), ("bastion-idle", 2.0f, -2.2f, 2.0f, 36.0f, 0.0f), ("bastion-top", 1.0f, -2.2f, 2.4f, 70.0f, 0.0f),
                    ("ships", 0.0f, -5.2f, 3.4f, 34.0f, 0.0f), ("caravel", 0.15f, -5.2f, 1.5f, 28.0f, 0.0f), ("caravel-side", 0.15f, -5.2f, 1.5f, 24.0f, 90.0f),
                    ("galleon", 1.05f, -5.2f, 1.7f, 28.0f, 0.0f), ("galleon-side", 1.05f, -5.2f, 1.7f, 22.0f, 90.0f), ("galleon-stern", 1.05f, -5.2f, 1.7f, 30.0f, 200.0f),
                    ("fields", 0.0f, -8.0f, 5.0f, 50.0f, 0.0f), ("fields-close", 0.55f, -8.0f, 2.0f, 46.0f, 0.0f), ("fields-low", 0.55f, -8.0f, 1.8f, 24.0f, 0.0f),
                    ("marks", 0.0f, -10.4f, 2.6f, 34.0f, 0.0f), ("marks-close", -0.2f, -10.4f, 1.4f, 14.0f, 0.0f),
                    // P1 rows: z -12.8 coke ovens (x -1.4, -0.9), canal (-0.2), lock (0.7), toll gate (1.4); -15.2 garden (-1.1, -0.5), society (-0.03, 0.33),
                    // exchange house (0.73, 1.18); -18.4 the Palace site and stages (x -2.2 .. 2.2)
                    ("coke", -1.15f, -12.8f, 2.2f, 32.0f, 0.0f), ("coke-side", -1.4f, -12.8f, 1.8f, 30.0f, 70.0f), ("canal", 0.25f, -12.8f, 2.8f, 36.0f, 0.0f),
                    ("canal-lock", 0.7f, -12.8f, 2.0f, 30.0f, 25.0f), ("toll", 1.4f, -12.8f, 1.8f, 28.0f, 30.0f),
                    ("garden", -0.8f, -15.2f, 2.0f, 40.0f, 0.0f), ("garden-side", -1.1f, -15.2f, 1.9f, 30.0f, 40.0f), ("society", 0.15f, -15.2f, 1.7f, 26.0f, 0.0f),
                    ("society-side", 0.15f, -15.2f, 1.7f, 26.0f, 50.0f), ("exchange", 0.95f, -15.2f, 1.8f, 26.0f, 0.0f), ("exchange-side", 0.95f, -15.2f, 1.8f, 28.0f, 55.0f),
                    ("civic", 0.0f, -15.2f, 3.6f, 38.0f, 0.0f),
                    ("palace", 0.0f, -18.4f, 4.6f, 42.0f, 0.0f), ("palace-done", 2.2f, -18.4f, 2.6f, 28.0f, 0.0f), ("palace-done-side", 2.2f, -18.4f, 2.6f, 30.0f, 60.0f),
                    ("palace-stages", -0.6f, -18.4f, 3.4f, 34.0f, 20.0f), ("palace-top", 2.2f, -18.4f, 3.0f, 70.0f, 0.0f),
                    // P1 figures, row z -21.6 (a soldier at x -2.1, then engineer -1.75, miner -1.45, navigator -1.1, botanist -0.7, operative -0.35, bargeman 0.0, coachman 0.4, coach 0.9)
                    ("figures", -0.2f, -21.6f, 2.8f, 30.0f, 0.0f), ("figures-a", -1.3f, -21.6f, 2.7f, 24.0f, 0.0f), ("figures-b", -0.1f, -21.6f, 2.7f, 24.0f, 0.0f),
                    ("figures-side", -0.9f, -21.6f, 2.7f, 24.0f, 70.0f), ("figures-back", -0.9f, -21.6f, 2.7f, 26.0f, 160.0f),
                    ("coach", 0.9f, -21.6f, 2.7f, 30.0f, 0.0f), ("coach-side", 0.9f, -21.6f, 2.7f, 26.0f, 80.0f),
                    // bastion damage, row z -24.6 (x -2.3 whole, -1.15 cracked, 0.0 breached, 1.2 ruined; E5 walls at 2.2, 2.6, 3.0)
                    ("breach", 0.0f, -24.6f, 4.6f, 42.0f, 0.0f), ("breach-close", 0.0f, -24.6f, 2.2f, 34.0f, 270.0f), ("breach-cracked", -1.15f, -24.6f, 2.2f, 34.0f, 270.0f),
                    ("breach-ruin", 1.2f, -24.6f, 2.2f, 34.0f, 270.0f), ("breach-top", 0.0f, -24.6f, 3.0f, 75.0f, 0.0f), ("breach-walls", 2.6f, -24.6f, 2.6f, 30.0f, 0.0f),
                    // fishing and sugar, row z -27.4 (lugger -1.8, trawling -1.2, bank -0.5, cane 0.4, cut cane 1.5); cargo, row z -29.8 (x -0.3 .. 0.3)
                    ("fish", -0.2f, -27.4f, 3.4f, 36.0f, 0.0f), ("fish-lugger", -1.8f, -27.4f, 1.6f, 28.0f, 30.0f), ("fish-lugger-side", -1.8f, -27.4f, 1.6f, 24.0f, 90.0f),
                    ("fish-netting", -1.2f, -27.4f, 1.8f, 34.0f, 140.0f), ("fish-bank", -0.5f, -27.4f, 1.6f, 40.0f, 0.0f),
                    ("cane", 0.95f, -27.4f, 3.2f, 48.0f, 0.0f), ("cane-close", 0.4f, -27.4f, 1.9f, 36.0f, 20.0f), ("cane-cut", 1.5f, -27.4f, 1.9f, 36.0f, 20.0f),
                    ("cargo", 0.0f, -29.8f, 1.3f, 34.0f, 0.0f), ("cargo-close", -0.1f, -29.8f, 1.0f, 28.0f, 25.0f),
                    // the ocean lanes, z -31.6 .. -37: three lanes (bold, medium with a galleon escort and a wreck, faded), ships along them
                    ("lanes", 0.0f, -34.4f, 4.4f, 50.0f, 0.0f), ("lanes-region", 0.0f, -34.4f, 9.0f, 55.0f, 0.0f), ("lanes-close", -1.6f, -34.0f, 2.6f, 36.0f, 20.0f),
                    ("lanes-wreck", 0.6f, -34.3f, 1.6f, 32.0f, 10.0f), ("lanes-low", 1.5f, -34.0f, 2.2f, 22.0f, 0.0f),
                    // colonies, z -42 .. -45: content (-3.8), strained (-1.3), blockaded (1.3, galleon at 2.5), independent (3.8); a founding at (-0.4, -45.2)
                    ("colony", 0.0f, -42.4f, 4.4f, 46.0f, 0.0f), ("colony-content", -3.8f, -42.0f, 1.9f, 34.0f, 0.0f), ("colony-strained", -1.3f, -42.6f, 1.9f, 34.0f, 0.0f),
                    ("colony-blockaded", 1.6f, -41.8f, 2.2f, 34.0f, 0.0f), ("colony-free", 3.8f, -42.6f, 1.9f, 34.0f, 0.0f), ("colony-founding", -0.4f, -45.0f, 1.6f, 28.0f, 30.0f),
                    ("colony-region", 0.0f, -43.0f, 9.0f, 52.0f, 0.0f),
                    // P2 row z 5.4 (nearer the stage's warm middle: a prop far from the map's middle latitude gets snow): embassy flag (-2.05), observatory (-1.6), greenhouse (-1.0),
                    // news board (-0.4), harbor (0.3) and galleon (1.2), crops (1.75 .. 2.15); row z 8.2: a soldier (-1.05), merchant (-0.75), master mason (-0.45), then the extra cargo (-0.2 .. 0.8)
                    ("p2", 0.0f, 5.4f, 3.6f, 38.0f, 0.0f), ("p2-embassy", -2.05f, 5.4f, 1.5f, 28.0f, 20.0f), ("p2-observatory", -1.6f, 5.4f, 1.6f, 26.0f, 20.0f),
                    ("p2-greenhouse", -1.0f, 5.4f, 1.8f, 32.0f, 15.0f), ("p2-board", -0.4f, 5.4f, 1.5f, 26.0f, 20.0f), ("p2-harbor", 0.75f, 5.4f, 2.4f, 30.0f, 20.0f),
                    ("p2-crops", 1.95f, 5.4f, 1.1f, 26.0f, 0.0f), ("p2-figures", -0.75f, 8.2f, 1.8f, 24.0f, 0.0f), ("p2-cargo", 0.3f, 8.2f, 1.4f, 30.0f, 15.0f),
                })
                {
                    string itemName = item;
                    // --discovery-only=mine,bastion : photograph only the shots whose name starts with one of these (a short run, for a busy machine)
                    string? discOnly = ArgumentValue("--discovery-only=");
                    if (discOnly is not null && !Array.Exists(discOnly.Split(','), o => itemName.StartsWith(o))) continue;
                    float x = dx, z = dz, zm = zoom, pitch = pitchDeg, yaw = yawDeg;
                    Step(() =>
                    {
                        _pitch = Mathf.DegToRad(pitch);
                        _yaw = _yawTarget = Mathf.DegToRad(yaw);
                        _moveAnimating = false;
                        _target = new Vector3(discOrigin.X + x, discOrigin.Y, discOrigin.Z + z);
                        ZoomTo(zm);
                        UpdateCamera();
                    }, 3.0f);
                    Shot($"disc-{itemName}");
                }
                // the chart grain (docs/MVP/39 §5): switched on for one wide shot of the lanes and colonies, then off again
                string? discChart = ArgumentValue("--discovery-only=");
                if (discChart is null || Array.Exists(discChart.Split(','), o => "chart".StartsWith(o)))
                {
                    Step(() =>
                    {
                        _visualRenderer!.Call("set_chart_grain", 1.0f);
                        _moveAnimating = false;
                        _target = new Vector3(discOrigin.X, discOrigin.Y, discOrigin.Z - 38.0f);
                        _pitch = Mathf.DegToRad(50.0f);
                        _yaw = _yawTarget = 0.0f;
                        ZoomTo(9.0f);
                        UpdateCamera();
                    }, 3.0f);
                    Shot("disc-chart");
                    Step(() => _visualRenderer!.Call("set_chart_grain", 0.0f), 0.5f);
                }
                break;
            case "fief-overlays":
                // the Faith & Fief route and spread overlays (docs/MVP/32 §7, §8.4) on the live map round the capital, with synthetic data from
                // LowPoly3DView.show_fief_overlay_demo: pilgrimage routes with way-posts and pilgrims, quarantine, disease spreading and outbreaks
                Vector3 overlayAt = Vector3.Zero;
                Step(() =>
                {
                    if (_hudLayer is not null) _hudLayer.Visible = false;
                    if (_scrimLayer is not null) _scrimLayer.Visible = false;
                    _visualRenderer!.Call("lock_season", 0);
                    _session!.SetPaused(true);
                    FrameCapital(true);
                }, 2.0f);
                Step(() =>
                {
                    overlayAt = (Vector3)_visualRenderer!.Call("show_fief_overlay_demo");
                    if (overlayAt != Vector3.Zero) { _moveAnimating = false; _target = overlayAt; UpdateCamera(); }
                }, 2.0f);
                foreach (var (shot, zoom, pitchDeg, yawDeg) in new[]
                {
                    ("region", 14.0f, 52.0f, 0.0f), ("wide", 8.0f, 50.0f, 0.0f), ("town", 5.0f, 44.0f, 0.0f), ("town-b", 5.0f, 44.0f, 120.0f),
                    ("close", 3.2f, 36.0f, 30.0f), ("close-b", 3.2f, 36.0f, 150.0f), ("close-c", 3.2f, 36.0f, 270.0f),
                })
                {
                    string shotName = shot;
                    float zm = zoom, pitch = pitchDeg, yaw = yawDeg;
                    Step(() =>
                    {
                        _pitch = Mathf.DegToRad(pitch);
                        _yaw = _yawTarget = Mathf.DegToRad(yaw);
                        _moveAnimating = false;
                        if (overlayAt != Vector3.Zero) _target = overlayAt;
                        SetZoom(zm);
                        UpdateCamera();
                    }, 2.6f);
                    Shot($"overlay-{shotName}");
                }
                // the quarantine gate across its route, and a pilgrimage way-post's route from above
                Step(() =>
                {
                    Vector3 gate = (Vector3)_visualRenderer!.Call("fief_gate_focus");
                    if (gate != Vector3.Zero) { _pitch = Mathf.DegToRad(34.0f); _yaw = _yawTarget = Mathf.DegToRad(20.0f); _moveAnimating = false; _target = gate; SetZoom(2.7f); UpdateCamera(); }
                }, 2.6f);
                Shot("overlay-gate");
                break;
            case "defense-village":
                // --start-minute=30 --viewer=-1 --dev-walls=1..3 [--dev-gatehouse] [--dev-castle=1..4] (debug builds): the capital behind its stone walls with
                // its castle, from afar and close up; --looks-debug gives it every look
                Step(() =>
                {
                    if (_hudLayer is not null) _hudLayer.Visible = false;
                    if (_scrimLayer is not null) _scrimLayer.Visible = false;
                    _visualRenderer!.Call("lock_season", 0);
                    _session!.SetPaused(true);
                    FrameCapital(true);
                }, 3.0f);
                foreach (var (defenseShot, defenseZoom) in new[] { ("wide", 8.0f), ("village", 5.0f), ("close", 3.0f) })
                {
                    float zoom = defenseZoom;
                    string shot = defenseShot;
                    Step(() => { _moveAnimating = false; FrameCapital(true); SetZoom(zoom); }, 2.5f);
                    Shot($"defense-{shot}");
                }
                Step(() =>
                {
                    Vector3 at = (Vector3)_visualRenderer!.Call("castle_focus");
                    if (at != Vector3.Zero) { _moveAnimating = false; _target = at; SetZoom(2.6f); }
                }, 2.5f);
                Shot("defense-castle");
                break;
            case "plate-gallery":
                // Docs/MVP/33: every settlement name-plate variant on sand, grass, snow, forest and water, drawn straight from the overlay.
                // --start-minute=30 --viewer=0 --always-on-top
                Step(() =>
                {
                    if (_hudLayer is not null) _hudLayer.Visible = false;
                    if (_scrimLayer is not null) _scrimLayer.Visible = false;
                    EnsurePlates().ShowGallery();
                }, 1.0f);
                Shot("plate-gallery");
                Step(() => EnsurePlates().ShowGallery(1), 1.0f);
                Shot("plate-gallery-state");
                Step(() => EnsurePlates().ShowGallery(2), 1.0f);
                Shot("plate-gallery-small");
                Step(() => EnsurePlates().ShowGallery(3), 1.0f);
                Shot("plate-gallery-names");
                Step(() => EnsurePlates().ShowGallery(4), 1.0f);
                Shot("plate-gallery-motion");
                break;
            case "plates":
                // Docs/MVP/33: the live map at each zoom band, with the HUD hidden, then once with it. --start-minute=30 --viewer=0 --always-on-top
                Step(() =>
                {
                    _session!.SetPaused(true);
                    if (_hudLayer is not null) _hudLayer.Visible = false;
                    if (_scrimLayer is not null) _scrimLayer.Visible = false;
                    FrameCapital(true);
                }, 2.0f);
                foreach (float plateZoom in new[] { 4.0f, 8.0f, 12.0f, 20.0f, 40.0f, 90.0f })
                {
                    float zoomNow = plateZoom;
                    Step(() => { _moveAnimating = false; SetZoom(zoomNow); }, 1.2f);
                    Shot($"plates-z{(int)zoomNow:00}");
                }
                Step(() =>
                {
                    if (_hudLayer is not null) _hudLayer.Visible = true;
                    _moveAnimating = false;
                    SetZoom(12.0f);
                }, 1.2f);
                Shot("plates-with-hud");
                Step(() =>
                {
                    // Hit test: a click on each plate's ribbon must give back its own settlement's tile; one far from any plate gives none.
                    for (int i = 0; i < _current!.SettlementCount; i++)
                    {
                        int settlement = _current.SettlementIndex[i];
                        if (_plates is null || !_plates.TryGetAnchor(settlement, out Vector2 anchor, out PlateLevel level)) { GD.Print($"SCN plate {settlement}: not shown"); continue; }
                        bool hit = _plates.TryPickTile(anchor + new Vector2(0, -14), out int tile);
                        bool miss = _plates.TryPickTile(anchor + new Vector2(400, 0), out int _);
                        GD.Print($"SCN plate {settlement}: level={level} anchor={anchor} hit={hit} tile={tile} expected={_current.SettlementTile[i]} farMiss={!miss}");
                    }
                }, 0.5f);
                Step(() =>
                {
                    // The hover line: the pointer rests on the first plate shown, as a mouse would (plate-hover).
                    for (int i = 0; i < _current!.SettlementCount; i++)
                        if (_plates is not null && _plates.TryGetAnchor(_current.SettlementIndex[i], out Vector2 anchor, out _))
                        {
                            _hoverActive = true; _hoverScreen = anchor + new Vector2(0, -14);
                            break;
                        }
                }, 0.8f);
                Shot("plates-hover");
                // Flicker check: zoomed out, the pointer rests on a pip; hovering must settle on one level, not alternate every frame.
                Step(() => { _hoverActive = false; _moveAnimating = false; SetZoom(90.0f); }, 1.2f);
                Step(() =>
                {
                    for (int i = 0; i < _current!.SettlementCount; i++)
                        if (_plates is not null && _plates.TryGetAnchor(_current.SettlementIndex[i], out Vector2 anchor, out PlateLevel level))
                        {
                            GD.Print($"SCN flicker: rest level={level} anchor={anchor}");
                            _hoverActive = true; _hoverScreen = anchor + new Vector2(0, -4);
                            break;
                        }
                }, 0.05f);
                for (int f = 0; f < 8; f++)
                    Step(() =>
                    {
                        for (int i = 0; i < _current!.SettlementCount; i++)
                            if (_plates is not null && _plates.TryGetAnchor(_current.SettlementIndex[i], out Vector2 anchor, out PlateLevel level))
                            { GD.Print($"SCN flicker: level={level} anchor={anchor}"); break; }
                    }, 0.04f);
                // Phase 3: the "Names only" and "Off" settings, then a double-click on a plate.
                Step(() => { _hoverActive = false; _uiSettings.SettlementPlates = PlateMode.NamesOnly; _moveAnimating = false; SetZoom(12.0f); if (_hudLayer is not null) _hudLayer.Visible = false; }, 1.2f);
                Shot("plates-names-z12");
                Step(() => { _moveAnimating = false; SetZoom(28.0f); }, 1.2f);
                Shot("plates-names-z28");
                Step(() =>
                {
                    _uiSettings.SettlementPlates = PlateMode.Off;
                    _moveAnimating = false; SetZoom(12.0f);
                }, 1.2f);
                Shot("plates-off");
                Step(() =>
                {
                    bool any = false;
                    for (int i = 0; i < _current!.SettlementCount; i++)
                        if (_plates is not null && _plates.TryGetAnchor(_current.SettlementIndex[i], out _, out _)) any = true;
                    GD.Print($"SCN plates off: any plate hit-testable={any}");
                    _uiSettings.SettlementPlates = PlateMode.Full;
                }, 0.8f);
                Step(() =>
                {
                    for (int i = 0; i < _current!.SettlementCount; i++)
                    {
                        if (_plates is null || !_plates.TryGetAnchor(_current.SettlementIndex[i], out Vector2 anchor, out _)) continue;
                        _pinnedTile = -1;
                        Vector3 before = _target;
                        Vector2 at = anchor + new Vector2(0, -14);
                        HandleMouseButton(new InputEventMouseButton { Position = at, ButtonIndex = MouseButton.Left, Pressed = true });
                        HandleMouseButton(new InputEventMouseButton { Position = at, ButtonIndex = MouseButton.Left, Pressed = false });
                        HandleMouseButton(new InputEventMouseButton { Position = at, ButtonIndex = MouseButton.Left, Pressed = true, DoubleClick = true });
                        HandleMouseButton(new InputEventMouseButton { Position = at, ButtonIndex = MouseButton.Left, Pressed = false });
                        GD.Print($"SCN double-click: pinned={_pinnedTile} expected={_current.SettlementTile[i]} moving={_moveAnimating} before={before}");
                        break;
                    }
                }, 2.0f);
                Step(() => { _hudLayer!.Visible = true; GD.Print($"SCN double-click after: target={_target} zoom={_zoom}"); }, 0.5f);
                Shot("plates-doubleclick");
                break;
            case "core-gallery":
                // --start-minute=30 --viewer=-1 --dev-core-gallery --looks-debug [--layout-dump=FILE] (debug builds): one settlement of each
                // stage (docs/MVP/31 WP6c), each captured with the default core layout.
                // Run with --always-on-top so the window keeps drawing.
                const string corePrefix = "core";
                Step(() =>
                {
                    if (_hudLayer is not null) _hudLayer.Visible = false;
                    if (_scrimLayer is not null) _scrimLayer.Visible = false;
                    if (_plateLayer is not null) _plateLayer.Visible = false;
                    _visualRenderer!.Call("lock_season", 0);
                    _session!.SetPaused(true);
                    FrameCapital(true);
                }, 4.0f);
                foreach (string coreStage in new[] { "band", "village", "town", "city", "iron", "coastal" })
                {
                    string stageName = coreStage;
                    foreach (var (view, zoom, pitch) in new[] { ("", 5.0f, 50.0f), ("_top", 6.0f, 80.0f), ("_close", 3.0f, 42.0f), ("_wide", 8.5f, 80.0f), ("_wideangle", 7.0f, 48.0f) })
                    {
                        string suffix = view;
                        float zm = zoom, pt = pitch;
                        Step(() =>
                        {
                            Vector3 at = (Vector3)_visualRenderer!.Call("core_gallery_focus", stageName);
                            if (at == Vector3.Zero) return;
                            _moveAnimating = false;
                            _target = at;
                            _yaw = _yawTarget = 0.0f;
                            _pitch = Mathf.DegToRad(pt);
                            SetZoom(zm);
                        }, 2.5f);
                        Shot($"{corePrefix}_{stageName}{suffix}");
                    }
                }
                break;
            case "travel-village":
                // --start-minute=30 --viewer=-1 --dev-roads --dev-harbor (debug builds): paved roads from the capital with their bridges, and a harbor; run
                // with --always-on-top so the window keeps drawing
                Step(() =>
                {
                    if (_hudLayer is not null) _hudLayer.Visible = false;
                    if (_scrimLayer is not null) _scrimLayer.Visible = false;
                    _visualRenderer!.Call("lock_season", 0);
                    _session!.SetPaused(true);
                    FrameCapital(true);
                }, 3.0f);
                foreach (var (travelShot, travelZoom) in new[] { ("wide", 12.0f), ("village", 6.0f) })
                {
                    float zoom = travelZoom;
                    string shot = travelShot;
                    Step(() => { _moveAnimating = false; FrameCapital(true); SetZoom(zoom); }, 2.5f);
                    Shot($"travel-{shot}");
                }
                foreach (var (focus, focusZoom) in new[] { ("bridge_focus", 3.0f), ("harbor_focus", 3.2f) })
                {
                    string call = focus;
                    float zoom = focusZoom;
                    Step(() =>
                    {
                        Vector3 at = (Vector3)_visualRenderer!.Call(call);
                        if (at != Vector3.Zero) { _moveAnimating = false; _target = at; SetZoom(zoom); }
                    }, 2.5f);
                    Shot($"travel-{call}");
                }
                break;
            case "war-village":
                // --start-minute=30 --viewer=-1 --dev-forge=2 --dev-soldiers=6 --dev-siege=300 [--dev-walls=2 --dev-gatehouse] (debug builds): the capital with a forge at
                // work, its garrison drawn up, and a siege engine train working the wall down; run with --always-on-top
                Step(() =>
                {
                    if (_hudLayer is not null) _hudLayer.Visible = false;
                    if (_scrimLayer is not null) _scrimLayer.Visible = false;
                    _visualRenderer!.Call("lock_season", 0);
                    _session!.SetPaused(false);
                    _session.SetSpeedIndex(0);
                    FrameCapital(true);
                }, 3.0f);
                foreach (var (warShot, warZoom) in new[] { ("wide", 9.0f), ("village", 5.0f), ("close", 3.0f) })
                {
                    float zoom = warZoom;
                    string shot = warShot;
                    Step(() => { _moveAnimating = false; FrameCapital(true); SetZoom(zoom); }, 2.5f);
                    Shot($"war-{shot}");
                }
                foreach (var (focus, focusZoom) in new[] { ("forge_focus", 2.7f), ("siege_focus", 3.0f), ("siege_focus", 3.0f), ("siege_focus", 3.0f) })
                {
                    string call = focus;
                    float zoom = focusZoom;
                    Step(() =>
                    {
                        Vector3 at = (Vector3)_visualRenderer!.Call(call);
                        if (at != Vector3.Zero) { _moveAnimating = false; _target = at; SetZoom(zoom); }
                    }, 2.5f);
                    Shot($"war-{call}-{_scenario.Count}");
                }
                // --cannon-burst: a besieger with gunpowder (--looks-debug) trains a cannon on the wall; a still every 0.2 s for 19 s, a little over one firing cycle at 1x (about 6 ticks a second)
                if (HasArgument("--cannon-burst"))
                {
                    Step(() =>
                    {
                        Vector3 at = (Vector3)_visualRenderer!.Call("cannon_focus");
                        if (at != Vector3.Zero) { _moveAnimating = false; _target = at; _pitch = Mathf.DegToRad(30.0f); SetZoom(1.9f); UpdateCamera(); }
                    }, 1.5f);
                    float burstStart = t;
                    for (int k = 0; k < 95; k++)
                    {
                        string burstName = $"cannon-{k:00}";
                        _scenario.Add((burstStart + 0.2f * k, () => TakeScenarioShot(burstName)));
                    }
                    t = burstStart + 0.2f * 95 + 0.5f;
                }
                break;
            case "works-village":
                // --start-minute=30 --viewer=-1 --dev-works --dev-site=2 [--dev-walls=2] (debug builds): the capital with the Iron civic works, an aqueduct and a building
                // going up; run with --always-on-top
                Step(() =>
                {
                    if (_hudLayer is not null) _hudLayer.Visible = false;
                    if (_scrimLayer is not null) _scrimLayer.Visible = false;
                    _visualRenderer!.Call("lock_season", 0);
                    _session!.SetPaused(true);
                    FrameCapital(true);
                }, 3.0f);
                foreach (var (worksShot, worksZoom) in new[] { ("wide", 9.0f), ("village", 5.5f) })
                {
                    float zoom = worksZoom;
                    string shot = worksShot;
                    Step(() => { _moveAnimating = false; FrameCapital(true); SetZoom(zoom); }, 2.5f);
                    Shot($"works-{shot}");
                }
                foreach (var kind in new[] { "academy", "theatre", "bathhouse", "crane", "site", "aqueduct" })
                {
                    string call = kind;
                    Step(() =>
                    {
                        Vector3 at = (Vector3)_visualRenderer!.Call("works_focus", call);
                        if (at != Vector3.Zero) { _moveAnimating = false; _target = at; SetZoom(2.7f); }
                    }, 2.5f);
                    Shot($"works-{call}");
                }
                break;
            case "wonders-village":
                // --start-minute=30 --viewer=-1 --dev-wonders (debug builds): the capital with the Great Dome and the Great Library, and a coastal town with the Great
                // Lighthouse; run with --always-on-top
                Step(() =>
                {
                    if (_hudLayer is not null) _hudLayer.Visible = false;
                    if (_scrimLayer is not null) _scrimLayer.Visible = false;
                    _visualRenderer!.Call("lock_season", 0);
                    _session!.SetPaused(false);
                    _session.SetSpeedIndex(0);
                    FrameCapital(true);
                }, 3.0f);
                foreach (var (wondersShot, wondersZoom) in new[] { ("wide", 9.0f), ("village", 5.5f) })
                {
                    float zoom = wondersZoom;
                    string shot = wondersShot;
                    Step(() => { _moveAnimating = false; FrameCapital(true); SetZoom(zoom); }, 2.5f);
                    Shot($"wonders-{shot}");
                }
                foreach (var kind in new[] { "dome", "library", "lighthouse" })
                {
                    string call = kind;
                    Step(() =>
                    {
                        Vector3 at = (Vector3)_visualRenderer!.Call("works_focus", call);
                        if (at != Vector3.Zero) { _moveAnimating = false; _target = at; SetZoom(4.2f); }
                    }, 2.5f);
                    Shot($"wonders-{call}");
                }
                break;
            case "rule-village":
                // --start-minute=30 --viewer=-1 --dev-temple=1 --dev-faith=600 --dev-province (debug builds): the capital with a colonnaded temple (with --looks-debug), a rival's faith
                // planting its standards, and the standards of a province seat and the feudal contract; run with --always-on-top
                Step(() =>
                {
                    if (_hudLayer is not null) _hudLayer.Visible = false;
                    if (_scrimLayer is not null) _scrimLayer.Visible = false;
                    _visualRenderer!.Call("lock_season", 0);
                    _session!.SetPaused(true);
                    FrameCapital(true);
                }, 3.0f);
                foreach (var (ruleShot, ruleZoom) in new[] { ("wide", 9.0f), ("village", 5.0f), ("close", 3.2f) })
                {
                    float zoom = ruleZoom;
                    string shot = ruleShot;
                    Step(() => { _moveAnimating = false; FrameCapital(true); SetZoom(zoom); }, 2.5f);
                    Shot($"rule-{shot}");
                }
                break;
            case "trades-village":
                // --start-minute=30 --viewer=-1 --dev-trades --dev-blockade --dev-terraces --looks-debug (debug builds): the capital with a press and well, a frontier wall, terraced
                // fields, vineyards and olives, and a harbor with its galley under blockade; run with --always-on-top
                Step(() =>
                {
                    if (_hudLayer is not null) _hudLayer.Visible = false;
                    if (_scrimLayer is not null) _scrimLayer.Visible = false;
                    _visualRenderer!.Call("lock_season", 0);
                    _session!.SetPaused(true);
                    FrameCapital(true);
                }, 3.0f);
                foreach (var (tradesShot, tradesZoom) in new[] { ("wide", 10.0f), ("village", 5.0f) })
                {
                    float zoom = tradesZoom;
                    string shot = tradesShot;
                    Step(() => { _moveAnimating = false; FrameCapital(true); SetZoom(zoom); }, 2.5f);
                    Shot($"trades-{shot}");
                }
                foreach (var (focus, arg, focusZoom) in new[] { ("works_focus", "frontier", 4.0f), ("harbor_focus", "", 5.5f) })
                {
                    string call = focus, a = arg;
                    float zoom = focusZoom;
                    Step(() =>
                    {
                        Vector3 at = a.Length > 0 ? (Vector3)_visualRenderer!.Call(call, a) : (Vector3)_visualRenderer!.Call(call);
                        if (at != Vector3.Zero) { _moveAnimating = false; _target = at; SetZoom(zoom); }
                    }, 2.5f);
                    Shot($"trades-{(a.Length > 0 ? a : "harbor")}");
                }
                break;
            case "props-village":
                // --start-minute=30 --viewer=-1 --dev-works --dev-roads --dev-tribute --dev-league --looks-debug (debug builds): the capital with trade-goods stacks, a tribute banner and a
                // league standard, a bathhouse chimney smoking, relay posts along its roads and camel trains on the trade trails; run with --always-on-top
                Step(() =>
                {
                    if (_hudLayer is not null) _hudLayer.Visible = false;
                    if (_scrimLayer is not null) _scrimLayer.Visible = false;
                    _visualRenderer!.Call("lock_season", 0);
                    _session!.SetPaused(false);
                    _session.SetSpeedIndex(0);
                    FrameCapital(true);
                }, 3.0f);
                foreach (var (propsShot, propsZoom) in new[] { ("wide", 11.0f), ("village", 5.0f), ("close", 3.2f) })
                {
                    float zoom = propsZoom;
                    string shot = propsShot;
                    Step(() => { _moveAnimating = false; FrameCapital(true); SetZoom(zoom); }, 2.5f);
                    Shot($"props-{shot}");
                }
                foreach (var kind in new[] { "relay", "bathhouse" })
                {
                    string call = kind;
                    Step(() =>
                    {
                        Vector3 at = (Vector3)_visualRenderer!.Call("works_focus", call);
                        if (at != Vector3.Zero) { _moveAnimating = false; _target = at; SetZoom(3.0f); }
                    }, 2.5f);
                    Shot($"props-{call}");
                }
                Step(() =>
                {
                    Vector3 at = (Vector3)_visualRenderer!.Call("cart_focus");
                    if (at != Vector3.Zero) { _moveAnimating = false; _target = at; SetZoom(2.2f); }
                }, 2.5f);
                Shot("props-caravan");
                break;
            case "iron-life":
                // --chapter=iron --research-era=5 --start-minute=20: the human civilization is given the first five ages, the sim runs at speed for a
                // while so kits and fields appear, then the map is photographed from afar and close up (iron tools, scythes, mouldboard teams, tiled roofs)
                Step(() =>
                {
                    if (_hudLayer is not null) _hudLayer.Visible = false;
                    if (_scrimLayer is not null) _scrimLayer.Visible = false;
                    _visualRenderer!.Call("lock_season", 0);
                    _session!.SetPaused(false);
                    _session.SetSpeedIndex(3);
                    FrameCapital();
                }, float.TryParse(ArgumentValue("--wait="), out float waitSeconds) ? waitSeconds : 90.0f);
                Step(() => { _session!.SetSpeedIndex(1); FrameCapital(); ZoomTo(7.0f); }, 2.0f);
                Shot("life-wide");
                Step(() => ZoomTo(4.0f), 1.2f);
                Shot("life-village");
                Step(() => ZoomTo(2.4f), 1.2f);
                Shot("life-close");
                for (int i = 0; i < 3; i++)
                {
                    int n = i;
                    Step(() =>
                    {
                        Vector3 at = (Vector3)_visualRenderer!.Call("team_focus");
                        if (at != Vector3.Zero) { _target = at; ZoomTo(1.7f); UpdateCamera(); }
                    }, 1.0f);
                    Shot($"life-team-{n}");
                    Step(() => { }, 3.0f);
                }
                break;
            case "burn":
                // --start-minute=14: learn both projects, run fast until the first fire, then watch it at half speed and the years after
                Step(() => { FrameCapital(); ZoomTo(6.0f); GrantProject(FindProjectByName("Landscape Burning")); GrantProject(FindProjectByName("Slash-and-Burn")); _session!.SetSpeedIndex(3); }, 0.5f);
                for (int i = 0; i < 260; i++)
                    Step(() =>
                    {
                        if (_burnSeen) return;
                        var f = (Vector3)_visualRenderer!.Call("burn_focus");
                        if (f != Vector3.Zero) { _burnSeen = true; _target = f; ZoomTo(3.4f); _session!.SetSpeedIndex(0); }
                    }, 0.05f);
                for (int i = 0; i < 7; i++)
                {
                    int n = i;
                    Shot($"burn-{n}");
                    Step(() => { }, 2.2f);
                }
                Step(() => { _session!.SetSpeedIndex(3); ZoomTo(4.6f); }, 6.0f);
                Shot("burn-after");
                Step(() => { }, 20.0f);
                Shot("burn-later");
                Step(() => { }, 40.0f);
                Shot("burn-regrown");
                break;
            case "feast":
                // --start-minute=14: learn Feasting, run fast until the first feast, then watch it at half speed
                Step(() => { FrameCapital(); ZoomTo(6.0f); GrantProject(FindProjectByName("Feasting")); _session!.SetSpeedIndex(3); }, 0.5f);
                for (int i = 0; i < 260; i++)
                    Step(() =>
                    {
                        if (_feastSeen) return;
                        var f = (Vector3)_visualRenderer!.Call("feast_focus");
                        if (f != Vector3.Zero) { _feastSeen = true; _target = f; ZoomTo(3.3f); _session!.SetSpeedIndex(0); }
                    }, 0.05f);
                for (int i = 0; i < 8; i++)
                {
                    int n = i;
                    Shot($"feast-{n}");
                    Step(() => { }, 3.0f);
                }
                break;
            case "glide-fixed":
                Step(() => { FrameCapital(); _target += new Vector3(1.5f, 0, 1.0f); ZoomTo(5.0f); _session!.SetPaused(true); }, 1.6f);
                Step(() => _lerpOverride = 0.0f, 0.4f);
                Shot("fixed-0");
                Step(() => _lerpOverride = 0.5f, 0.4f);
                Shot("fixed-5");
                Step(() => _lerpOverride = 1.0f, 0.4f);
                Shot("fixed-10");
                break;
            case "skirmish":
                // --start-minute=30 --viewer=-1 [--reduce-motion]: civ 1 raids civ 0's largest village three times (raiders win, defenders
                // win, a raiders' assault) and each fight is photographed through its stages; onDone is logged with its time
                int skTile = -1;
                Step(() =>
                {
                    if (_hudLayer is not null) _hudLayer.Visible = false;
                    if (_scrimLayer is not null) _scrimLayer.Visible = false;
                    _visualRenderer!.Call("lock_season", 0);
                    _session!.SetPaused(true);
                    int best = -1;
                    for (int i = 0; i < _current!.SettlementCount; i++)
                        if (_current.SettlementCiv[i] == 0 && (best < 0 || _current.SettlementPopulation[i] > _current.SettlementPopulation[best])) best = i;
                    skTile = best >= 0 ? _current.SettlementTile[best] : -1;
                    Vector3 c = TileCenter(skTile % _current.Width, skTile / _current.Width);
                    MoveCameraTo(new Vector3(c.X, _terrainHeights[skTile], c.Z), 3.0f, instant: true);
                    UpdateCamera();
                }, 1.5f);
                foreach (var (label, spec) in new[]
                {
                    ("win", new SkirmishSpec(0, 1, 0, true, 8, 6, 1, 4)),
                    ("hold", new SkirmishSpec(0, 1, 0, false, 6, 14, 4, 2)),
                    ("assault", new SkirmishSpec(0, 1, 0, true, 22, 18, 5, 12, Assault: true)),
                })
                {
                    string skLabel = label;
                    SkirmishSpec skSpec = spec;
                    float started = 0, startAt = t;
                    Step(() =>
                    {
                        started = _scenarioClock;
                        bool ok = StartSkirmish(skSpec with { Tile = skTile }, () => GD.Print($"SCN skirmish {skLabel} done after {_scenarioClock - started:0.00}s"));
                        Vector3 f = (Vector3)_visualRenderer!.Call("skirmish_focus");
                        GD.Print($"SCN skirmish {skLabel} started={ok} tile={skTile} focus={f}");
                        if (f != Vector3.Zero) { _target = f; UpdateCamera(); }
                    }, 0.35f);
                    foreach (float at in new[] { 0.35f, 0.8f, 1.3f, 1.8f, 2.3f, 2.8f, 3.3f, 3.9f, 4.4f })
                    {
                        string shotName = $"skirmish-{skLabel}-{at:0.00}s";
                        _scenario.Add((startAt + at, () => TakeScenarioShot(shotName)));
                    }
                    t = startAt + 4.8f + 1.2f;
                }
                Step(() => ZoomTo(9.0f), 0.2f);
                Step(() => StartSkirmish(new SkirmishSpec(skTile, 1, 0, true, 8, 6, 1, 4), () => GD.Print("SCN skirmish wide done")), 1.6f);
                Shot("skirmish-wide");
                Step(() => { }, 3.0f);
                break;
            case "raid-report":
                {
                    // --start-minute=30 --viewer=0: how a raid is told to the player. A launch toast, then a won raid (loot, toast, floater),
                    // then a raid the player suffered; the HUD stays up so the toasts show.
                    int rrTile = -1, rrViewer = 0;
                    Step(() =>
                    {
                        _session!.SetPaused(true);
                        rrViewer = Math.Max(0, _current!.ViewerCiv);
                        int best = -1;
                        for (int i = 0; i < _current.SettlementCount; i++)
                            if (_current.SettlementCiv[i] == rrViewer && (best < 0 || _current.SettlementPopulation[i] > _current.SettlementPopulation[best])) best = i;
                        rrTile = best >= 0 ? _current.SettlementTile[best] : 0;
                        Vector3 c = TileCenter(rrTile % _current.Width, rrTile / _current.Width);
                        MoveCameraTo(new Vector3(c.X, _terrainHeights[rrTile], c.Z), 6.0f, instant: true);
                        UpdateCamera();
                    }, 1.5f);
                    ViewEvent Ev(ViewEventKind kind, int a, int b, int c, sbyte civ, sbyte other)
                        => new() { Kind = kind, A = a, B = b, C = c, Tile = rrTile, Settlement = -1, Civ = civ, Other = other, Project = -1, Figure = -1, Tier = ViewEventTier.Milestone };
                    int Fight(int raiders, int defenders, int raidersDown, int defendersDown) => raiders | defenders << 8 | raidersDown << 16 | defendersDown << 24;
                    Step(() => HandleEvent(Ev(ViewEventKind.RaidLaunched, 9, 0, RaidTarget.Settlement, (sbyte)rrViewer, 1), rrViewer, _current!), 0.6f);
                    Shot("raid-report-launched");
                    Step(() => HandleEvent(Ev(ViewEventKind.RaidResolved, 1, 24, 0, (sbyte)rrViewer, 1) with { C = 0 }, rrViewer, _current!), 0.8f);
                    Shot("raid-report-won");
                    Step(() => { }, 3.5f);
                    Step(() => HandleEvent(Ev(ViewEventKind.RaidResolved, 2, 31, 0, 1, (sbyte)rrViewer) with { C = Fight(9, 5, 2, 3) }, rrViewer, _current!), 5.0f);
                    Shot("raid-report-suffered");
                    Step(() => { }, 1.0f);
                    break;
                }
            case "decree-refused":
                // --start-minute=14: queue a Mine Decree on a far tile (index > 127) as the player would, run a few seasons, and report
                // the refusal. Before the CivOrNone fix this aborted the process with an OverflowException on the sim thread.
                Step(() =>
                {
                    int civ = Math.Max(0, _current!.ViewerCiv);
                    _session!.Queue(PlayerCommands.Decree(_session.Tick, civ, DecreeKind.Mine, 1000, 0));
                    _session.SetPaused(false);
                    _session.SetSpeedIndex(3);
                }, 25.0f);
                Step(() =>
                {
                    int refused = 0;
                    for (int i = 0; i < _current!.EventCount; i++)
                        if (_current.Events[i].Kind == ViewEventKind.OrderRefused) refused++;
                    GD.Print($"SCN decree-refused tick={_current.Tick} refusedEvents={refused}");
                }, 0.5f);
                Shot("decree-refused");
                break;
            case "typography":
                // Tour of every panel for the type and colour pass (docs/MVP/ui-typography.md). Add --ui-debug to log the top-bar wing widths.
                Step(() => GD.Print($"SCN topbar viewport={GetViewport().GetVisibleRect().Size} cluster={_timeCluster?.GetGlobalRect()} logo={_pauseLogo?.GetGlobalRect()} " +
                    $"left={_timeLeftWing?.GetGlobalRect()} right={_timeRightWing?.GetGlobalRect()} civ={_civCard?.GetGlobalRect()} topRight={_topRight?.GetGlobalRect()} iconsOnly={_topRightIconsOnly}"), 0.1f);
                Shot("ty-01-hud");
                Step(() => { _hoverScreen = new Vector2(800, 450); _hoverActive = true; _hoverMoved = true; _hoverRest = 1; _peekCard = true; _peekAnchor = _hoverScreen; });
                Shot("ty-02-tile");
                Step(() => { _hoverActive = false; _hoverMoved = true; HideTileCard(); });
                Step(() => ShowToast("Food warning", ToastKind.Critical, "A settlement may go hungry this winter.", 10, key: "t1"));
                Step(() => ShowToast("You met the Wave Folk", ToastKind.Milestone, "They are your neighbours now.", -1, "Open Diplomacy", () => ToggleDiplomacy(true), "t2"), 0.3f);
                Step(() => { ShowRivalAgeToast(1, 1); ShowRivalAgeToast(2, 1); }, 0.3f);
                Shot("ty-03-toasts");
                Step(() => OpenResearchWeb(-1), 1.0f);
                Shot("ty-04-web");
                Step(SelectFirstAlmostReady);
                Shot("ty-05-inspector");
                Step(() => SetResearchView(1), 1.2f);
                Shot("ty-06-map");
                Step(CloseResearchWeb);
                Step(() => OpenPeoplePanel(PeopleTab.Overview, int.MinValue), 1.0f);
                Shot("ty-07-people-overview");
                Step(() => OpenPeoplePanel(PeopleTab.Stores, int.MinValue), 1.0f);
                Shot("ty-08-people-stores");
                Step(() => OpenPeoplePanel(PeopleTab.Work, int.MinValue), 1.0f);
                Shot("ty-09-people-work");
                Step(() => OpenPeoplePanel(PeopleTab.Research, int.MinValue), 1.0f);
                Shot("ty-10-people-research");
                Step(ClosePeoplePanel);
                Step(() => { ShowToast("Food warning", ToastKind.Critical, "A settlement may go hungry this winter.", 10, key: "t4"); ToggleDiplomacy(true); });
                Shot("ty-11-diplomacy");
                Step(() => ToggleDecrees(true));
                Shot("ty-12-decrees");
                Step(() => ToggleDecrees(false));
                Step(() => ToggleChronicle(true));
                Shot("ty-13-chronicle");
                Step(() => ToggleChronicle(false));
                Step(() => ToggleGameMenu(true));
                Shot("ty-14-menu");
                Step(() => ToggleGameMenu(false));
                Step(() => ToggleHelp(true));
                Shot("ty-15-help");
                Step(() => ToggleHelp(false));
                Step(OpenSettings);
                Shot("ty-16-settings");
                Step(CloseSettings);
                Step(() => ShowIntroModal(true));
                Shot("ty-17-intro");
                Step(DismissIntro);
                Step(CloseResearchWeb);
                Step(() => ShowConfirm("Load the quick save?", "Your current match will be replaced by the one saved with F5.", "Load", () => { }));
                Shot("ty-17b-confirm");
                Step(() => CloseModal(_confirmModal!));
                Step(() => OpenPeoplePanel(PeopleTab.Work, int.MinValue), 0.3f);
                Step(ClosePeoplePanel);
                Step(() => GrantProject(FindProjectByName("Fire Keeping")), 1.2f);
                Shot("ty-18-moment");
                Step(() => { if (_catalog is not null) ShowAgeBanner(Math.Max(0, FindProjectByName("Fire Keeping")), 1); }, 0.6f);
                Shot("ty-19-age-banner");
                Step(() => _session?.SetPaused(true), 0.6f);
                Shot("ty-20-paused");
                Step(() =>
                {
                    // Longest date strings the wing is sized for (paused, so no refresh overwrites them).
                    if (_yearLabel is not null) UiKit.SetText(_yearLabel, "Year 888");
                    if (_seasonLabel is not null) { UiKit.SetText(_seasonLabel, "16 YEARS LEFT"); _seasonLabel.AddThemeColorOverride("font_color", UiTokens.Warning); }
                }, 0.3f);
                Shot("ty-20b-longest-date");
                Step(ShowEndScreen, 1.0f);
                Shot("ty-21-end");
                break;
            case "dev":
                Step(ToggleDevOverlay);
                Step(() => OpenResearchWeb(-1), 3.0f);
                Step(() => GD.Print($"SCN ui_ms_with_web={_uiUpdateMs:0.000} refresh_ms={_hudRefreshMs:0.000} fps={Engine.GetFramesPerSecond()} figures={_current!.FigureCount}"), 0.2f);
                Shot("dev");
                Step(CloseResearchWeb, 3.0f);
                Step(() => GD.Print($"SCN ui_ms_idle={_uiUpdateMs:0.000} refresh_ms={_hudRefreshMs:0.000} fps={Engine.GetFramesPerSecond()}"), 0.2f);
                break;
            default:
                GD.PushWarning($"Unknown scenario '{name}'.");
                return;
        }
        Step(() => GetTree().Quit(), 0.3f);
        _scenarioActive = true;
    }

    private static void InjectKey(Key key)
    {
        Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = true });
        Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = false });
    }

    private static void InjectWheel(Vector2 position, bool up)
    {
        var press = new InputEventMouseButton { ButtonIndex = up ? MouseButton.WheelUp : MouseButton.WheelDown, Pressed = true, Position = position, GlobalPosition = position };
        Input.ParseInputEvent(press);
        Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = up ? MouseButton.WheelUp : MouseButton.WheelDown, Pressed = false, Position = position, GlobalPosition = position });
    }

    private static void InjectClick(Vector2 position, MouseButton button)
    {
        Input.ParseInputEvent(new InputEventMouseMotion { Position = position, GlobalPosition = position });
        Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = button, Pressed = true, Position = position, GlobalPosition = position });
        Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = button, Pressed = false, Position = position, GlobalPosition = position });
    }

    private static void InjectDrag(Vector2 from, Vector2 to, MouseButton button = MouseButton.Left)
    {
        Input.ParseInputEvent(new InputEventMouseMotion { Position = from, GlobalPosition = from });
        Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = button, Pressed = true, Position = from, GlobalPosition = from });
        const int steps = 6;
        Vector2 last = from;
        for (int i = 1; i <= steps; i++)
        {
            Vector2 p = from.Lerp(to, i / (float)steps);
            Input.ParseInputEvent(new InputEventMouseMotion
            {
                Position = p, GlobalPosition = p, Relative = p - last,
                ButtonMask = button == MouseButton.Left ? MouseButtonMask.Left : MouseButtonMask.Right,
            });
            last = p;
        }
        Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = button, Pressed = false, Position = to, GlobalPosition = to });
    }

    private static void InjectRightDrag(Vector2 from, Vector2 to) => InjectDrag(from, to, MouseButton.Right);

    /// <summary>Capture aid: put the camera on a tile at once, at a zoom (the animated FocusTile is cancelled by the scenario's own zoom steps).</summary>
    private void FocusTileNow(int tile, float zoom)
    {
        if (_current is null || tile < 0 || tile >= _current.Width * _current.Height) return;
        Vector3 center = TileCenter(tile % _current.Width, tile / _current.Width);
        MoveCameraTo(new Vector3(center.X, _terrainHeights[tile], center.Z), zoom, instant: true);
    }

    private int BestVisibleModernTown(bool rivalOnly = false)
    {
        if (_current is null || !_current.Modern.Active) return -1;
        int best = -1, bestScore = 0;
        for (int i = 0; i < _current.SettlementCount && i < _current.Modern.SettlementSkylineFlags.Length; i++)
        {
            if (rivalOnly && _current.SettlementCiv[i] == _current.ViewerCiv) continue;
            if ((_current.SettlementFlags[i] & (ushort)SettlementViewFlags.Remembered) != 0) continue;
            int tile = _current.SettlementTile[i];
            if ((uint)tile >= (uint)_current.Visibility.Length || _current.Visibility[tile] != (byte)TileVisibility.Visible) continue;
            byte skyline = _current.Modern.SettlementSkylineFlags[i];
            int score =
                ((skyline & ModernFrame.SkylineLitGrid) != 0 ? 100 : 0) +
                ((skyline & ModernFrame.SkylineSkyscraper) != 0 ? 70 : 0) +
                ((skyline & ModernFrame.SkylineSuburb) != 0 ? 60 : 0) +
                ((skyline & ModernFrame.SkylineBroadcastMast) != 0 ? 45 : 0) +
                ((skyline & ModernFrame.SkylineStationWorking) != 0 ? 40 : 0) +
                ((skyline & ModernFrame.SkylineRefineryFlare) != 0 ? 30 : 0) +
                ((skyline & ModernFrame.SkylineReactor) != 0 ? 25 : 0) +
                ((skyline & ModernFrame.SkylineAirfield) != 0 ? 20 : 0);
            if (score > bestScore || (score == bestScore && score > 0 && _current.SettlementPopulation[i] > _current.SettlementPopulation[best]))
            {
                best = i;
                bestScore = score;
            }
        }
        return best;
    }

    private void CenterOnDepositCluster()
    {
        if (_session is null || _current is null) return;
        int w = _current.Width, h = _current.Height, best = -1, bestCount = 0;
        for (int tile = 0; tile < w * h; tile++)
        {
            if (_current.KnownDeposits[tile] == 0) continue;
            int count = 0, tx = tile % w, ty = tile / w;
            for (int dy = -3; dy <= 3; dy++)
                for (int dx = -3; dx <= 3; dx++)
                {
                    int x = tx + dx, y = ty + dy;
                    if (x >= 0 && y >= 0 && x < w && y < h && _current.KnownDeposits[y * w + x] != 0) count++;
                }
            if (count > bestCount) { bestCount = count; best = tile; }
        }
        GD.Print($"SCN deposit cluster tile={best} known={bestCount}");
        if (best < 0) return;
        _target = TileCenter(best % w, best / w);
        ClampTarget();
        UpdateCamera();
    }

    /// <summary>Prints the renderer's counters for what is on screen (the draw calls, objects, primitives, particle emitters and frame time), tagged with where the camera is.</summary>
    private void PrintRenderCost(string label, float zoom)
    {
        int emitters = 0;
        var stack = new System.Collections.Generic.Stack<Node>();
        stack.Push(GetTree().Root);
        while (stack.Count > 0)
        {
            Node n = stack.Pop();
            if (n is GpuParticles3D) emitters++;
            foreach (Node c in n.GetChildren()) stack.Push(c);
        }
        GD.Print($"COST {label} zoom={zoom} drawCalls={Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame)} objects={Performance.GetMonitor(Performance.Monitor.RenderTotalObjectsInFrame)} "
            + $"primitives={Performance.GetMonitor(Performance.Monitor.RenderTotalPrimitivesInFrame)} emitters={emitters} fps={Performance.GetMonitor(Performance.Monitor.TimeFps)} "
            + $"processMs={Performance.GetMonitor(Performance.Monitor.TimeProcess) * 1000.0:F2}");
    }

    private void TakeScenarioShot(string name)
    {
        Error error = SaveScreenshot(Path.Combine(_scenarioDir!, name + ".png"));
        GD.Print($"Scenario shot {name}: {error} (zoom {_zoom:0.0}, target {_target}, tick {_session?.Tick}, frames drawn {Engine.GetFramesDrawn()})");
    }

    private void TickScenario(float delta)
    {
        if (!_scenarioActive) return;
        _scenarioClock += Math.Min(delta, 0.25f);   // a hitching frame must not run several steps at once: a shot would capture the picture from before them
        while (_scenarioIndex < _scenario.Count && _scenarioClock >= _scenario[_scenarioIndex].At)
        {
            Action run = _scenario[_scenarioIndex].Run;
            _scenarioIndex++;
            run();
        }
    }

    /// <summary>For the era-lens shots: the known project in the furthest age with the most prerequisites in earlier ages, preferring one not learned yet.</summary>
    private void SelectCrossAgeProject()
    {
        if (_mapView?.Layout is not { } layout || _catalog is null) return;
        int best = -1, bestScore = int.MinValue;
        for (int p = 0; p < layout.Count; p++)
        {
            if (!layout.Placed[p] || layout.Gate[p] || !IsKnownToPlayer(p)) continue;
            int era = layout.Era[p], older = 0;
            foreach (int r in layout.Prerequisites[p]) if (layout.Era[r] < era) older++;
            int score = era * 100 + older * 10 + (StateOf(p) is CivSim.Sim.Research.ProjectState.Completed ? 0 : 5);
            if (score > bestScore) { bestScore = score; best = p; }
        }
        if (best < 0) return;
        _mapCenterNext = true;
        SelectResearchProject(best);
    }

    private int FindProjectByName(string name)
    {
        if (_catalog is null) return -1;
        foreach (var def in _catalog.Projects) if (def.Name == name) return def.Index;
        return -1;
    }

    /// <summary>Test grant through the normal command path (CommandKind.CompleteProject).</summary>
    private bool _voyageFound, _burnSeen, _feastSeen;

    private void GrantProject(int project)
    {
        if (_session is null || project < 0) return;
        _session.Queue(new Command(_session.Tick, 0, CommandKind.CompleteProject, project, 0, 0));
    }
}
