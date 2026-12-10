import SwiftUI
import UIKit

struct ContentView: View {
    @EnvironmentObject var model: DeckModel

    var body: some View {
        ZStack {
            WallpaperView()

            if !model.layout.pages.isEmpty || model.connected {
                HStack(spacing: 0) {
                    mainArea
                        .frame(maxWidth: .infinity, maxHeight: .infinity)
                    RailView()
                        .padding(.trailing, 6)
                }
                .opacity(model.asleep ? 0 : 1)
            } else if !model.asleep {
                StatusView()
            }

            if let toast = model.toast, !model.asleep {
                VStack {
                    ToastView(toast: toast)
                        .transition(.move(edge: .top).combined(with: .opacity))
                    Spacer()
                }
                .padding(.top, 6)
            }

            if model.asleep {
                // Écran noir : sur un OLED les pixels sont éteints
                Color.black.ignoresSafeArea()
                    .contentShape(Rectangle())
                    .onTapGesture { model.tapWhileAsleep() }
                if model.showStatus { StatusView() }
            }
        }
        .statusBarHidden(true)
        .onAppear { model.becameActive() }
    }

    @ViewBuilder
    private var mainArea: some View {
        switch model.tab {
        case .deck:
            if model.layout.pages.isEmpty {
                StatusView()
            } else {
                DeckPagesView()
                    .transition(.opacity)
            }
        case .music:
            MusicView().transition(.opacity.combined(with: .scale(scale: 0.97)))
        case .stream:
            StreamView().transition(.opacity.combined(with: .scale(scale: 0.97)))
        case .settings:
            SettingsView().transition(.opacity)
        }
    }
}

// MARK: - Fond d'écran

struct WallpaperView: View {
    @EnvironmentObject var model: DeckModel

    var body: some View {
        ZStack {
            Color.black
            if let img = DeckImageCache.image(model.layout.wallpaper) {
                Image(uiImage: img)
                    .resizable()
                    .scaledToFill()
                    .overlay(Color.black.opacity(0.25))
            } else if let c = Color(hex: model.layout.wallpaperColor) {
                LinearGradient(colors: [c.opacity(0.9), c.opacity(0.35), .black],
                               startPoint: .topLeading, endPoint: .bottomTrailing)
            } else {
                // fond par défaut : quelques halos de couleur, pour que le verre ait quelque chose à refléter
                ZStack {
                    Circle().fill(Color(hex: "#5856D6")!.opacity(0.45)).frame(width: 420).blur(radius: 120).offset(x: -260, y: -120)
                    Circle().fill(Color(hex: "#FF2D55")!.opacity(0.30)).frame(width: 360).blur(radius: 120).offset(x: 280, y: 140)
                    Circle().fill(Color(hex: "#00C7BE")!.opacity(0.25)).frame(width: 300).blur(radius: 110).offset(x: 40, y: -160)
                }
            }
        }
        .ignoresSafeArea()
        .clipped()
    }
}

// MARK: - Rail de droite (Deck / Musique / Stream / Réglages)

struct RailView: View {
    @EnvironmentObject var model: DeckModel

    var body: some View {
        VStack(spacing: 10) {
            ForEach(DeckTab.allCases) { t in
                Button { model.select(tab: t) } label: {
                    ZStack(alignment: .topTrailing) {
                        Image(systemName: t.icon)
                            .font(.system(size: 19, weight: .semibold))
                            .foregroundStyle(.white.opacity(model.tab == t ? 1 : 0.65))
                            .frame(width: 46, height: 46)
                            .contentShape(Rectangle())
                        if t == .stream && (model.obs.live || model.obs.rec) {
                            Circle().fill(Color.red).frame(width: 9, height: 9)
                                .overlay(Circle().stroke(.white.opacity(0.8), lineWidth: 1))
                                .offset(x: -6, y: 6)
                        } else if t == .music && model.media.playing {
                            Circle().fill(Color.green).frame(width: 7, height: 7).offset(x: -7, y: 7)
                        }
                    }
                }
                .buttonStyle(PressStyle())
                .glass(model.tab == t ? tint(for: t) : Color(white: 0.25), radius: 16, enabled: model.glassOn,
                       interactive: true, strength: model.tab == t ? 0.7 : 0.25)
                .accessibilityLabel(t.title)
            }
            Spacer(minLength: 0)
            if let cpu = model.cpu {
                VStack(spacing: 1) {
                    Text("CPU").font(.system(size: 9, weight: .bold)).opacity(0.6)
                    Text("\(Int(cpu))%").font(.system(size: 12, weight: .semibold).monospacedDigit())
                }
                .foregroundStyle(cpu >= 90 ? Color.red : Color.white.opacity(0.8))
            }
            Circle()
                .fill(model.connected ? Color.green : Color.orange)
                .frame(width: 7, height: 7)
                .accessibilityLabel(model.connected ? "Connecté" : "Déconnecté")
        }
        .padding(.vertical, 8)
        .padding(.horizontal, 5)
        .glass(Color(white: 0.15), radius: 24, enabled: model.glassOn, strength: 0.25)
        .padding(.vertical, 8)
    }

    private func tint(for t: DeckTab) -> Color {
        switch t {
        case .deck: return .blue
        case .music: return .pink
        case .stream: return .red
        case .settings: return .gray
        }
    }
}

// MARK: - Messages

struct ToastView: View {
    @EnvironmentObject var model: DeckModel
    let toast: Toast

    var body: some View {
        HStack(spacing: 8) {
            Image(systemName: toast.error ? "exclamationmark.triangle.fill" : "checkmark.circle.fill")
            Text(toast.text).font(.system(size: 14, weight: .semibold)).lineLimit(2)
        }
        .foregroundStyle(.white)
        .padding(.horizontal, 16)
        .padding(.vertical, 10)
        .glass(toast.error ? .red : .green, radius: 20, enabled: model.glassOn, strength: 0.6)
        .onTapGesture { withAnimation { model.toast = nil } }
    }
}

struct StatusView: View {
    @EnvironmentObject var model: DeckModel

    var body: some View {
        VStack(spacing: 14) {
            Image(systemName: model.connected ? "checkmark.circle" : "cable.connector")
                .font(.system(size: 44, weight: .light))
            Text(model.connected ? "Connecté au PC" : "En attente du PC…")
                .font(.title3.weight(.medium))
            if !model.connected {
                Text("Vérifiez que le câble est branché et que l'agent iPhone Deck tourne sur le PC.")
                    .font(.footnote)
                    .multilineTextAlignment(.center)
                    .frame(maxWidth: 380)
            }
        }
        .foregroundStyle(.white.opacity(0.75))
        .padding()
    }
}

// MARK: - Pages de boutons

struct DeckPagesView: View {
    @EnvironmentObject var model: DeckModel

    /// Dernière page « normale » (sous un dossier ouvert)
    private var basePage: Int {
        if model.inFolder {
            return model.visiblePages.last(where: { $0 < model.page }) ?? model.visiblePages.first ?? 0
        }
        return model.page
    }

    var body: some View {
        let selection = Binding<Int>(
            get: { basePage },
            set: { newValue in
                guard newValue != model.page else { return }
                model.page = newValue
                model.haptic(.soft)
                model.pageShown(newValue)
            })
        ZStack {
            VStack(spacing: 6) {
                TabView(selection: selection) {
                    ForEach(model.visiblePages, id: \.self) { index in
                        DeckGrid(page: model.layout.pages[index], cols: model.layout.cols, rows: model.layout.rows)
                            .tag(index)
                    }
                }
                .tabViewStyle(.page(indexDisplayMode: .never))

                if model.visiblePages.count > 1 {
                    HStack(spacing: 7) {
                        ForEach(model.visiblePages, id: \.self) { i in
                            Capsule()
                                .fill(.white.opacity(i == basePage ? 0.85 : 0.25))
                                .frame(width: i == basePage ? 16 : 6, height: 6)
                        }
                    }
                    .animation(.spring(response: 0.3, dampingFraction: 0.8), value: basePage)
                    .padding(.bottom, 2)
                }
            }
            .padding(.horizontal, 8)
            .padding(.vertical, 6)
            .blur(radius: model.inFolder ? 8 : 0)
            .allowsHitTesting(!model.inFolder)

            if model.inFolder {
                FolderView(index: model.page)
                    .transition(.scale(scale: 0.85).combined(with: .opacity))
            }
        }
        .animation(.spring(response: 0.35, dampingFraction: 0.85), value: model.inFolder)
    }
}

/// Un dossier : une page cachée qui s'ouvre par-dessus les autres
struct FolderView: View {
    @EnvironmentObject var model: DeckModel
    let index: Int

    var body: some View {
        if model.layout.pages.indices.contains(index) {
            let page = model.layout.pages[index]
            VStack(spacing: 8) {
                HStack {
                    Button { model.closeFolder() } label: {
                        Label("Retour", systemImage: "chevron.left")
                            .font(.system(size: 15, weight: .semibold))
                            .padding(.horizontal, 12).padding(.vertical, 7)
                    }
                    .buttonStyle(PressStyle())
                    .glass(Color(white: 0.35), radius: 16, enabled: model.glassOn, interactive: true, strength: 0.4)
                    Spacer()
                    Text(page.name).font(.system(size: 16, weight: .bold))
                    Spacer()
                    Color.clear.frame(width: 90, height: 1)
                }
                .foregroundStyle(.white)
                DeckGrid(page: page, cols: model.layout.cols, rows: model.layout.rows)
            }
            .padding(12)
            .glass(Color(white: 0.1), radius: 28, enabled: model.glassOn, strength: 0.35)
            .padding(10)
        }
    }
}

struct DeckGrid: View {
    let page: DeckPage
    let cols: Int
    let rows: Int
    private let spacing: CGFloat = 10

    var body: some View {
        GeometryReader { geo in
            let c = max(cols, 1), r = max(rows, 1)
            let w = (geo.size.width - spacing * CGFloat(c - 1)) / CGFloat(c)
            let h = (geo.size.height - spacing * CGFloat(r - 1)) / CGFloat(r)
            let side = max(min(w, h), 10)
            VStack(spacing: spacing) {
                ForEach(0..<r, id: \.self) { row in
                    HStack(spacing: spacing) {
                        ForEach(0..<c, id: \.self) { col in
                            let index = row * c + col
                            if index < page.buttons.count, let button = page.buttons[index] {
                                DeckButtonView(button: button)
                                    .frame(width: side, height: side)
                            } else {
                                Color.clear.frame(width: side, height: side)
                            }
                        }
                    }
                }
            }
            .frame(width: geo.size.width, height: geo.size.height)
        }
    }
}

// MARK: - Un bouton

struct DeckButtonView: View {
    @EnvironmentObject var model: DeckModel
    let button: DeckButton
    var preview = false
    @State var longFired = false
    @State var pendingSingle: Task<Void, Never>?

    var body: some View {
        Button {
            guard !preview else { return }
            if longFired { longFired = false; return }
            if button.double == true {
                // double appui : on attend un court instant avant de valider un appui simple
                if let pending = pendingSingle {
                    pending.cancel()
                    pendingSingle = nil
                    model.press(button, double: true)
                } else {
                    pendingSingle = Task { @MainActor in
                        try? await Task.sleep(nanoseconds: 280_000_000)
                        guard !Task.isCancelled else { return }
                        pendingSingle = nil
                        model.press(button)
                    }
                }
            } else {
                model.press(button)
            }
        } label: {
            DeckTile(button: button)
        }
        .buttonStyle(PressStyle())
        .simultaneousGesture(
            LongPressGesture(minimumDuration: 0.5).onEnded { _ in
                guard !preview else { return }
                pendingSingle?.cancel()
                pendingSingle = nil
                longFired = true
                model.press(button, long: true)
            }
        )
    }
}

/// Le dessin d'un bouton (aussi utilisé comme aperçu dans les réglages)
struct DeckTile: View {
    @EnvironmentObject var model: DeckModel
    let button: DeckButton

    var body: some View {
        GeometryReader { geo in
            let s = geo.size.width
            let radius = s * 0.24
            let image = DeckImageCache.image(button.image)
            let isIcon = DeckImageCache.isIcon(button.image)
            let tint = Color(hex: button.background) ?? DeckPalette.color(for: button.id)
            let on = button.on == true
            ZStack {
                if let img = image, !isIcon {
                    // photo ou pochette en fond, assombrie en bas pour que le texte reste lisible
                    Image(uiImage: img)
                        .resizable()
                        .scaledToFill()
                        .frame(width: s, height: s)
                        .overlay(LinearGradient(colors: [.clear, .black.opacity(0.75)],
                                                startPoint: .center, endPoint: .bottom))
                        .clipShape(RoundedRectangle(cornerRadius: radius, style: .continuous))
                }
                VStack(spacing: s * 0.06) {
                    if image != nil && !isIcon {
                        Spacer(minLength: 0)
                    } else if let img = image {
                        Image(uiImage: img)
                            .resizable()
                            .interpolation(.high)
                            .scaledToFit()
                            .frame(width: s * (button.label == nil ? 0.55 : 0.42), height: s * (button.label == nil ? 0.55 : 0.42))
                            .shadow(color: .black.opacity(0.3), radius: 3, y: 2)
                    } else if let icon = button.icon, !icon.isEmpty {
                        DeckIcon(icon: icon, size: s * (button.label == nil ? 0.42 : 0.32))
                    }
                    if let label = button.label, !label.isEmpty {
                        Text(label)
                            .font(.system(size: max(s * 0.13, 9), weight: .semibold))
                            .lineLimit(2)
                            .minimumScaleFactor(0.6)
                            .multilineTextAlignment(.center)
                            .padding(.horizontal, s * 0.06)
                    }
                }
                .padding(.vertical, s * 0.08)
                .foregroundStyle(Color(hex: button.color) ?? .white)
                .shadow(color: .black.opacity(0.25), radius: 2, y: 1)
            }
            .frame(width: s, height: s)
            .glass(tint, radius: radius, enabled: model.glassOn, interactive: true, strength: on ? 0.85 : 0.5)
            .overlay(
                RoundedRectangle(cornerRadius: radius, style: .continuous)
                    .strokeBorder(.white.opacity(on ? 0.9 : 0), lineWidth: 2)
            )
            .shadow(color: on ? tint.opacity(0.7) : .clear, radius: on ? 10 : 0)
            .animation(.spring(response: 0.3, dampingFraction: 0.75), value: on)
        }
        .aspectRatio(1, contentMode: .fit)
    }
}
