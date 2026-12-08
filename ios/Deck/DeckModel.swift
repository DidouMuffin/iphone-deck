import SwiftUI
import UIKit

@MainActor
final class DeckModel: ObservableObject {
    @Published var layout: DeckLayout = .empty
    @Published var page: Int = 0
    @Published var connected = false
    @Published var asleep = false
    @Published var showStatus = false

    private let server = DeckServer()
    private var lastMessage = Date.distantPast
    private var disconnectedSince: Date? = Date()
    private var watchdog: Timer?
    private var statusHideTask: Task<Void, Never>?
    private var brightness: Double = 0.8
    private let haptic = UIImpactFeedbackGenerator(style: .medium)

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
                "version": 1,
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
            if let i = obj["index"] as? Int, i >= 0, i < layout.pages.count {
                withAnimation(.easeInOut(duration: 0.25)) { page = i }
            }
        case "sleep":
            setAsleep(true)
        case "wake":
            setAsleep(false)
        case "ping":
            server.send(["type": "pong"])
        default:
            break
        }
    }

    private func updateButton(id: String, with obj: [String: Any]) {
        for p in layout.pages.indices {
            for b in layout.pages[p].buttons.indices where layout.pages[p].buttons[b]?.id == id {
                var button = layout.pages[p].buttons[b]!
                button.label = obj["label"] as? String
                button.icon = obj["icon"] as? String
                button.color = obj["color"] as? String
                button.background = obj["background"] as? String
                button.on = obj["on"] as? Bool
                layout.pages[p].buttons[b] = button
            }
        }
    }

    // MARK: Actions de l'utilisateur

    func press(_ button: DeckButton, long: Bool = false) {
        haptic.impactOccurred(intensity: long ? 1.0 : 0.7)
        server.send(["type": "press", "id": button.id, "page": page, "long": long])
    }

    func pageShown(_ index: Int) {
        server.send(["type": "pageShown", "index": index])
    }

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
}
