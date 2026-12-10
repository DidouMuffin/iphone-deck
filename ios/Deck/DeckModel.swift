import SwiftUI
import UIKit

/// Les onglets du rail de droite
enum DeckTab: String, CaseIterable, Identifiable {
    case deck, music, stream, settings
    var id: String { rawValue }

    var title: String {
        switch self {
        case .deck: return "Deck"
        case .music: return "Musique"
        case .stream: return "Stream"
        case .settings: return "Réglages"
        }
    }

    var icon: String {
        switch self {
        case .deck: return "square.grid.3x3.fill"
        case .music: return "music.note"
        case .stream: return "dot.radiowaves.left.and.right"
        case .settings: return "gearshape.fill"
        }
    }
}

@MainActor
final class DeckModel: ObservableObject {
    @Published var layout: DeckLayout = .empty
    @Published var page: Int = 0
    @Published var connected = false
    @Published var asleep = false
    @Published var showStatus = false

    // Nouveaux écrans
    @Published var tab: DeckTab = .deck
    @Published var media = MediaState()
    @Published var cover: UIImage?
    @Published var obs = ObsState()
    @Published var cpu: Double?
    @Published var ram: Double?
    @Published var toast: Toast?

    // Réglages
    @Published var editConfig: EditConfig?
    @Published var savedConfig: EditConfig?
    @Published var saving = false
    @Published var saveError: String?
    @Published var apps: [AppItem] = []
    @Published var appsTotal = 0
    @Published var appsLoading = false

    private let server = DeckServer()
    private var lastMessage = Date.distantPast
    private var disconnectedSince: Date? = Date()
    private var watchdog: Timer?
    private var statusHideTask: Task<Void, Never>?
    private var toastTask: Task<Void, Never>?
    private var brightness: Double = 0.8
    private var obsWasConnected = false
    private var autoSwitchedToStream = false
    private let notify = UINotificationFeedbackGenerator()

    /// Délai sans nouvelles du PC avant de considérer la connexion perdue
    private let timeout: TimeInterval = 6
    /// Délai après la déconnexion avant d'éteindre l'écran
    private let sleepDelay: TimeInterval = 5

    init() {
        server.onMessage = { [weak self] obj, data in
            Task { @MainActor in self?.handle(obj, data: data) }
        }
        server.onConnectionChanged = { [weak self] up in
            Task { @MainActor in self?.connectionChanged(up) }
        }
    }

    // MARK: Réglages pratiques

    var hapticsOn: Bool { layout.haptics ?? true }
    var glassOn: Bool { layout.glass ?? true }

    /// Pages qu'on parcourt en glissant (les dossiers en sont exclus)
    var visiblePages: [Int] {
        let list = layout.pages.indices.filter { !(layout.pages[$0].hidden ?? false) }
        return list.isEmpty ? Array(layout.pages.indices) : list
    }

    /// La page affichée est un dossier : on la montre par-dessus, avec un bouton retour
    var inFolder: Bool {
        layout.pages.indices.contains(page) && (layout.pages[page].hidden ?? false) && visiblePages.count < layout.pages.count
    }

    // MARK: Cycle de vie

    func becameActive() {
        UIApplication.shared.isIdleTimerDisabled = true   // l'écran ne se verrouille jamais
        server.start()
        watchdog?.invalidate()
        watchdog = Timer.scheduledTimer(withTimeInterval: 1, repeats: true) { [weak self] _ in
            Task { @MainActor in self?.tick() }
        }
        applyBrightness()
    }

    func wentToBackground() {
        watchdog?.invalidate()
        watchdog = nil
        server.stop()
        connectionChanged(false)
    }

    private func tick() {
        if connected && Date().timeIntervalSince(lastMessage) > timeout {
            connectionChanged(false)
        }
        if !connected, let since = disconnectedSince, !asleep, Date().timeIntervalSince(since) > sleepDelay {
            setAsleep(true)
        }
    }

    private func connectionChanged(_ up: Bool) {
        if up {
            lastMessage = Date()
        } else if connected || disconnectedSince == nil {
            connected = false
            disconnectedSince = Date()
            saving = false
            appsLoading = false
        }
    }

    // MARK: Messages du PC

    private func handle(_ obj: [String: Any], data: Data) {
        lastMessage = Date()
        if !connected {
            connected = true
            disconnectedSince = nil
        }
        switch obj["type"] as? String {
        case "hello":
            server.send([
                "type": "hello",
                "app": "Deck",
                "version": 2,
                "device": Self.deviceModel(),
            ])
        case "layout":
            if let l = try? JSONDecoder().decode(DeckLayout.self, from: data) {
                layout = l
                page = min(max(l.page, 0), max(l.pages.count - 1, 0))
                if let b = l.brightness { brightness = b }
                setAsleep(false)
            }
        case "state":
            if let id = obj["id"] as? String { updateButton(id: id, with: obj) }
        case "page":
            if let i = Self.int(obj["index"]), i >= 0, i < layout.pages.count {
                withAnimation(.spring(response: 0.35, dampingFraction: 0.85)) {
                    page = i
                    tab = .deck
                }
            }
        case "sleep":
            setAsleep(true)
        case "wake":
            setAsleep(false)
        case "ping":
            server.send(["type": "pong"])
        case "toast":
            showToast(obj["text"] as? String ?? "", error: obj["error"] as? Bool ?? false)
        case "media":
            handleMedia(obj)
        case "obs":
            handleObs(obj)
        case "pc":
            cpu = Self.double(obj["cpu"])
            ram = Self.double(obj["ram"])
        case "config":
            if let raw = try? JSONDecoder().decode(ConfigEnvelope.self, from: data) {
                let cfg = EditConfig(raw: raw.config)
                savedConfig = cfg
                editConfig = cfg
            }
        case "configSaved":
            saving = false
            if obj["ok"] as? Bool == true {
                saveError = nil
                savedConfig = editConfig
                showToast("Réglages enregistrés sur le PC", error: false)
            } else {
                saveError = obj["error"] as? String ?? "Erreur inconnue"
                showToast(saveError ?? "", error: true)
            }
        case "apps":
            handleApps(obj)
        default:
            break
        }
    }

    private struct ConfigEnvelope: Decodable {
        let config: [String: JSONValue]
    }

    private func updateButton(id: String, with obj: [String: Any]) {
        for p in layout.pages.indices {
            for b in layout.pages[p].buttons.indices where layout.pages[p].buttons[b]?.id == id {
                guard var button = layout.pages[p].buttons[b] else { continue }
                button.label = obj["label"] as? String
                button.icon = obj["icon"] as? String
                button.color = obj["color"] as? String
                button.background = obj["background"] as? String
                button.on = obj["on"] as? Bool
                button.image = obj["image"] as? String
                if let d = obj["double"] as? Bool { button.double = d }
                layout.pages[p].buttons[b] = button
            }
        }
    }

    private func handleMedia(_ obj: [String: Any]) {
        var m = MediaState()
        m.has = obj["has"] as? Bool ?? false
        m.playing = obj["playing"] as? Bool ?? false
        m.title = obj["title"] as? String ?? ""
        m.artist = obj["artist"] as? String ?? ""
        m.album = obj["album"] as? String ?? ""
        m.app = obj["app"] as? String ?? ""
        m.pos = Self.double(obj["pos"]) ?? 0
        m.dur = Self.double(obj["dur"]) ?? 0
        m.volume = Self.double(obj["volume"])
        m.muted = obj["muted"] as? Bool ?? false
        m.source = obj["source"] as? String ?? "none"
        m.coverId = Self.int(obj["coverId"]) ?? 0
        m.receivedAt = Date()
        if let b64 = obj["cover"] as? String, let d = Data(base64Encoded: b64), let img = UIImage(data: d) {
            cover = img
        } else if m.coverId == 0 || !m.has {
            cover = nil
        }
        media = m
    }

    private func handleObs(_ obj: [String: Any]) {
        var o = ObsState()
        o.running = obj["running"] as? Bool ?? false
        o.connected = obj["connected"] as? Bool ?? false
        o.live = obj["live"] as? Bool ?? false
        o.rec = obj["rec"] as? Bool ?? false
        o.recPaused = obj["recPaused"] as? Bool ?? false
        o.liveMs = Self.double(obj["liveMs"]) ?? 0
        o.recMs = Self.double(obj["recMs"]) ?? 0
        o.scene = obj["scene"] as? String ?? ""
        o.scenes = (obj["scenes"] as? [Any])?.compactMap { $0 as? String } ?? []
        o.sources = ((obj["sources"] as? [Any]) ?? []).compactMap { item in
            guard let d = item as? [String: Any], let id = Self.int(d["id"]) else { return nil }
            return ObsSource(id: id, name: d["name"] as? String ?? "", on: d["on"] as? Bool ?? false)
        }
        o.audio = ((obj["audio"] as? [Any]) ?? []).compactMap { item in
            guard let d = item as? [String: Any], let name = d["name"] as? String else { return nil }
            return ObsAudio(name: name, kind: d["kind"] as? String ?? "", vol: Self.double(d["vol"]) ?? 0,
                            muted: d["muted"] as? Bool ?? false)
        }
        o.error = obj["error"] as? String
        o.receivedAt = Date()
        obs = o

        // OBS vient de se connecter : on propose (ou on passe à) l'écran Stream
        if o.connected && !obsWasConnected {
            if (layout.autoStream ?? true) && tab == .deck {
                withAnimation(.spring(response: 0.4, dampingFraction: 0.85)) { tab = .stream }
                autoSwitchedToStream = true
            } else {
                showToast("OBS est ouvert : onglet Stream disponible", error: false)
            }
        } else if !o.connected && obsWasConnected && autoSwitchedToStream && tab == .stream {
            withAnimation { tab = .deck }
            autoSwitchedToStream = false
        }
        obsWasConnected = o.connected
    }

    private func handleApps(_ obj: [String: Any]) {
        let offset = Self.int(obj["offset"]) ?? 0
        appsTotal = Self.int(obj["total"]) ?? 0
        let items: [AppItem] = ((obj["items"] as? [Any]) ?? []).compactMap { item in
            guard let d = item as? [String: Any], let path = d["path"] as? String else { return nil }
            return AppItem(name: d["name"] as? String ?? path, path: path, icon: d["icon"] as? String)
        }
        if offset == 0 { apps = items } else { apps.append(contentsOf: items) }
        appsLoading = !(obj["done"] as? Bool ?? true)
    }

    // MARK: Actions de l'utilisateur

    func press(_ button: DeckButton, long: Bool = false, double: Bool = false) {
        haptic(long ? .heavy : (double ? .rigid : .medium))
        server.send(["type": "press", "id": button.id, "page": page, "long": long, "double": double])
    }

    func pageShown(_ index: Int) {
        server.send(["type": "pageShown", "index": index])
    }

    func goTo(page index: Int) {
        guard layout.pages.indices.contains(index) else { return }
        withAnimation(.spring(response: 0.35, dampingFraction: 0.85)) { page = index }
        pageShown(index)
    }

    /// Ferme un dossier : retour à la dernière page normale
    func closeFolder() {
        haptic(.light)
        let target = visiblePages.last(where: { $0 < page }) ?? visiblePages.first ?? 0
        goTo(page: target)
    }

    func select(tab newTab: DeckTab) {
        guard tab != newTab else { return }
        haptic(.light)
        autoSwitchedToStream = false
        withAnimation(.spring(response: 0.35, dampingFraction: 0.85)) { tab = newTab }
        if newTab == .settings && editConfig == nil { requestConfig() }
    }

    func mediaCommand(_ what: String, value: Double? = nil, muted: Bool? = nil) {
        if what != "volume" && what != "seek" { haptic(.light) }
        var msg: [String: Any] = ["type": "media", "do": what]
        if let v = value { msg["value"] = v }
        if let m = muted { msg["muted"] = m }
        server.send(msg)
        // retour immédiat à l'écran, le PC confirmera
        switch what {
        case "playpause":
            media.pos = media.position(at: Date())
            media.receivedAt = Date()
            media.playing.toggle()
        case "seek":
            if let v = value { media.pos = v; media.receivedAt = Date() }
        case "volume":
            if let v = value { media.volume = v }
        case "mute":
            media.muted = muted ?? !media.muted
        default: break
        }
    }

    func obsCommand(_ what: String, extra: [String: Any] = [:], feedback: Bool = true) {
        if feedback { haptic(.medium) }
        var msg: [String: Any] = ["type": "obs", "do": what]
        for (k, v) in extra { msg[k] = v }
        server.send(msg)
    }

    func sendObsPassword(_ password: String) {
        server.send(["type": "obsPassword", "password": password])
    }

    func requestConfig() {
        server.send(["type": "getConfig"])
    }

    func requestApps(refresh: Bool = false) {
        appsLoading = true
        server.send(["type": "getApps", "refresh": refresh])
    }

    func saveConfig() {
        guard let cfg = editConfig else { return }
        saving = true
        saveError = nil
        haptic(.medium)
        server.send(["type": "saveConfig", "config": cfg.toJSON()])
    }

    func discardChanges() {
        editConfig = savedConfig
    }

    var hasUnsavedChanges: Bool { editConfig != nil && editConfig != savedConfig }

    /// Un appui sur l'écran éteint affiche brièvement l'état de la connexion.
    func tapWhileAsleep() {
        showStatus = true
        applyBrightness(forceOn: true)
        statusHideTask?.cancel()
        statusHideTask = Task { [weak self] in
            try? await Task.sleep(nanoseconds: 5_000_000_000)
            guard !Task.isCancelled else { return }
            self?.showStatus = false
            self?.applyBrightness()
        }
    }

    func showToast(_ text: String, error: Bool) {
        guard !text.isEmpty else { return }
        if error && hapticsOn { notify.notificationOccurred(.error) }
        withAnimation(.spring(response: 0.35, dampingFraction: 0.8)) { toast = Toast(text: text, error: error) }
        toastTask?.cancel()
        toastTask = Task { [weak self] in
            try? await Task.sleep(nanoseconds: 3_000_000_000)
            guard !Task.isCancelled else { return }
            withAnimation(.easeOut(duration: 0.3)) { self?.toast = nil }
        }
    }

    func haptic(_ style: UIImpactFeedbackGenerator.FeedbackStyle) {
        guard hapticsOn else { return }
        UIImpactFeedbackGenerator(style: style).impactOccurred()
    }

    /// Aperçu de la luminosité pendant qu'on bouge le curseur des réglages
    func previewBrightness(_ value: Double) {
        brightness = value
        applyBrightness()
    }

    // MARK: Veille

    private func setAsleep(_ value: Bool) {
        guard asleep != value else { applyBrightness(); return }
        withAnimation(.easeInOut(duration: 0.4)) { asleep = value }
        if !value { showStatus = false }
        applyBrightness()
    }

    private func applyBrightness(forceOn: Bool = false) {
        guard let screen = UIApplication.shared.connectedScenes
            .compactMap({ $0 as? UIWindowScene }).first?.screen else { return }
        screen.brightness = (asleep && !forceOn) ? 0 : CGFloat(brightness)
    }

    private static func deviceModel() -> String {
        var info = utsname()
        uname(&info)
        return withUnsafeBytes(of: &info.machine) { raw in
            String(decoding: raw.prefix(while: { $0 != 0 }), as: UTF8.self)
        }
    }

    // JSONSerialization donne des NSNumber : on accepte entiers et décimaux
    static func double(_ v: Any?) -> Double? {
        if let n = v as? NSNumber { return n.doubleValue }
        if let s = v as? String { return Double(s) }
        return nil
    }

    static func int(_ v: Any?) -> Int? {
        if let n = v as? NSNumber { return n.intValue }
        if let s = v as? String { return Int(s) }
        return nil
    }
}
