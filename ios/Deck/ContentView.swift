import SwiftUI
import UIKit

struct ContentView: View {
    @EnvironmentObject var model: DeckModel

    var body: some View {
        ZStack {
            Color.black.ignoresSafeArea()

            if !model.layout.pages.isEmpty {
                DeckPagesView()
                    .opacity(model.asleep ? 0 : 1)
            } else if !model.asleep {
                StatusView()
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

struct DeckPagesView: View {
    @EnvironmentObject var model: DeckModel

    var body: some View {
        VStack(spacing: 6) {
            TabView(selection: $model.page) {
                ForEach(Array(model.layout.pages.enumerated()), id: \.offset) { index, page in
                    DeckGrid(page: page, cols: model.layout.cols, rows: model.layout.rows)
                        .tag(index)
                }
            }
            .tabViewStyle(.page(indexDisplayMode: .never))
            .onChange(of: model.page) { model.pageShown($0) }

            if model.layout.pages.count > 1 {
                HStack(spacing: 7) {
                    ForEach(0..<model.layout.pages.count, id: \.self) { i in
                        Circle()
                            .fill(.white.opacity(i == model.page ? 0.8 : 0.25))
                            .frame(width: 6, height: 6)
                    }
                }
                .padding(.bottom, 2)
            }
        }
        .padding(.horizontal, 8)
        .padding(.vertical, 6)
    }
}

struct DeckGrid: View {
    let page: DeckPage
    let cols: Int
    let rows: Int
    private let spacing: CGFloat = 10

    var body: some View {
        GeometryReader { geo in
            let w = (geo.size.width - spacing * CGFloat(cols - 1)) / CGFloat(cols)
            let h = (geo.size.height - spacing * CGFloat(rows - 1)) / CGFloat(rows)
            let side = max(min(w, h), 10)
            VStack(spacing: spacing) {
                ForEach(0..<rows, id: \.self) { r in
                    HStack(spacing: spacing) {
                        ForEach(0..<cols, id: \.self) { c in
                            let index = r * cols + c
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

struct DeckButtonView: View {
    @EnvironmentObject var model: DeckModel
    let button: DeckButton
    @State private var longFired = false

    var body: some View {
        Button {
            if longFired { longFired = false; return }
            model.press(button)
        } label: {
            GeometryReader { geo in
                let s = geo.size.width
                ZStack {
                    RoundedRectangle(cornerRadius: s * 0.2, style: .continuous)
                        .fill(Color(hex: button.background) ?? Color(white: 0.13))
                    VStack(spacing: s * 0.06) {
                        if let icon = button.icon, !icon.isEmpty {
                            if UIImage(systemName: icon) != nil {
                                Image(systemName: icon)
                                    .font(.system(size: s * (button.label == nil ? 0.42 : 0.32), weight: .medium))
                            } else {
                                Text(icon).font(.system(size: s * (button.label == nil ? 0.45 : 0.34)))
                            }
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
                    .foregroundStyle(Color(hex: button.color) ?? .white)
                }
            }
        }
        .buttonStyle(PressStyle())
        .simultaneousGesture(
            LongPressGesture(minimumDuration: 0.6).onEnded { _ in
                longFired = true
                model.press(button, long: true)
            }
        )
    }
}

struct PressStyle: ButtonStyle {
    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .scaleEffect(configuration.isPressed ? 0.92 : 1)
            .brightness(configuration.isPressed ? 0.12 : 0)
            .animation(.easeOut(duration: 0.08), value: configuration.isPressed)
    }
}

extension Color {
    /// « #RRGGBB » ou « RRGGBB »
    init?(hex: String?) {
        guard var s = hex?.trimmingCharacters(in: .whitespaces), !s.isEmpty else { return nil }
        if s.hasPrefix("#") { s.removeFirst() }
        guard s.count == 6, let v = UInt32(s, radix: 16) else { return nil }
        self.init(red: Double((v >> 16) & 0xFF) / 255,
                  green: Double((v >> 8) & 0xFF) / 255,
                  blue: Double(v & 0xFF) / 255)
    }
}
