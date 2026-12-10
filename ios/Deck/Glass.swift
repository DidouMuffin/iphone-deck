import SwiftUI
import UIKit

// MARK: - Verre coloré
//
// iOS 26 : vrai « Liquid Glass » d'Apple (.glassEffect) teinté de la couleur du bouton.
// Avant iOS 26, ou si l'app a été compilée avec un Xcode plus ancien : matériau flou
// (.ultraThinMaterial) + dégradé de la couleur + reflet sur le bord.

struct GlassBackground: ViewModifier {
    var tint: Color
    var cornerRadius: CGFloat
    var enabled: Bool = true
    var interactive: Bool = false
    var strength: Double = 0.55

    private var shape: RoundedRectangle {
        RoundedRectangle(cornerRadius: cornerRadius, style: .continuous)
    }

    @ViewBuilder
    func body(content: Content) -> some View {
        if enabled {
            glass(content)
        } else {
            content.background(shape.fill(tint))
        }
    }

    @ViewBuilder
    private func glass(_ content: Content) -> some View {
        #if compiler(>=6.2)
        if #available(iOS 26.0, *) {
            content.glassEffect(.regular.tint(tint.opacity(strength)).interactive(interactive), in: shape)
        } else {
            fallback(content)
        }
        #else
        fallback(content)
        #endif
    }

    private func fallback(_ content: Content) -> some View {
        content.background(
            ZStack {
                shape.fill(.ultraThinMaterial)
                shape.fill(LinearGradient(colors: [tint.opacity(min(strength + 0.3, 0.95)), tint.opacity(strength * 0.6)],
                                          startPoint: .topLeading, endPoint: .bottomTrailing))
                // reflet : bord clair en haut, presque invisible en bas
                shape.strokeBorder(LinearGradient(colors: [.white.opacity(0.55), .white.opacity(0.08)],
                                                  startPoint: .top, endPoint: .bottom), lineWidth: 1)
            }
            .shadow(color: tint.opacity(0.35), radius: 8, x: 0, y: 4)
        )
    }
}

extension View {
    func glass(_ tint: Color, radius: CGFloat, enabled: Bool = true, interactive: Bool = false, strength: Double = 0.55) -> some View {
        modifier(GlassBackground(tint: tint, cornerRadius: radius, enabled: enabled, interactive: interactive, strength: strength))
    }
}

/// Bouton rond en verre (lecteur, stream…)
struct GlassCircleButton: View {
    @EnvironmentObject var model: DeckModel
    let icon: String
    var tint: Color = .white
    var size: CGFloat = 52
    var iconScale: CGFloat = 0.4
    var active = false
    let action: () -> Void

    var body: some View {
        Button(action: action) {
            Image(systemName: icon)
                .font(.system(size: size * iconScale, weight: .semibold))
                .foregroundStyle(.white)
                .frame(width: size, height: size)
                .contentShape(Circle())
        }
        .buttonStyle(PressStyle())
        .glass(active ? tint : tint.opacity(0.35), radius: size / 2, enabled: model.glassOn, interactive: true,
               strength: active ? 0.75 : 0.35)
    }
}

/// Petite pastille en verre (scènes, sources…)
struct GlassChip: View {
    @EnvironmentObject var model: DeckModel
    let title: String
    var icon: String?
    var tint: Color = .blue
    var selected = false
    let action: () -> Void

    var body: some View {
        Button(action: action) {
            HStack(spacing: 6) {
                if let icon = icon { Image(systemName: icon).font(.system(size: 13, weight: .semibold)) }
                Text(title).font(.system(size: 14, weight: .semibold)).lineLimit(1)
            }
            .foregroundStyle(.white.opacity(selected ? 1 : 0.8))
            .padding(.horizontal, 14)
            .padding(.vertical, 9)
            .contentShape(Capsule())
        }
        .buttonStyle(PressStyle())
        .glass(selected ? tint : Color(white: 0.3), radius: 19, enabled: model.glassOn, interactive: true,
               strength: selected ? 0.8 : 0.3)
        .animation(.spring(response: 0.3, dampingFraction: 0.8), value: selected)
    }
}

struct PressStyle: ButtonStyle {
    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .scaleEffect(configuration.isPressed ? 0.92 : 1)
            .brightness(configuration.isPressed ? 0.12 : 0)
            .animation(.spring(response: 0.2, dampingFraction: 0.6), value: configuration.isPressed)
    }
}

// MARK: - Couleurs

enum DeckPalette {
    /// Couleurs vives proposées dans l'éditeur et utilisées par défaut (une par bouton)
    static let hex: [String] = [
        "#FF3B30", "#FF9500", "#FFCC00", "#34C759", "#00C7BE", "#30B0C7",
        "#007AFF", "#5856D6", "#AF52DE", "#FF2D55", "#A2845E", "#8E8E93",
    ]

    /// Couleur stable pour un bouton sans couleur de fond (même bouton = même couleur)
    static func color(for id: String) -> Color {
        let sum = id.unicodeScalars.reduce(0) { ($0 &* 31 &+ Int($1.value)) & 0xFFFF }
        return Color(hex: hex[sum % hex.count]) ?? .blue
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

    /// « #RRGGBB » (pour l'enregistrer dans config.json)
    var hexString: String {
        var r: CGFloat = 0, g: CGFloat = 0, b: CGFloat = 0, a: CGFloat = 0
        UIColor(self).getRed(&r, green: &g, blue: &b, alpha: &a)
        func c(_ v: CGFloat) -> Int { Int((min(max(v, 0), 1) * 255).rounded()) }
        return String(format: "#%02X%02X%02X", c(r), c(g), c(b))
    }
}

// MARK: - Images

/// Décode une seule fois les images en base64 (pochettes, icônes), puis les garde en mémoire.
enum DeckImageCache {
    private static let cache: NSCache<NSString, UIImage> = {
        let c = NSCache<NSString, UIImage>()
        c.countLimit = 300
        return c
    }()

    static func image(_ base64: String?) -> UIImage? {
        guard let base64 = base64, !base64.isEmpty else { return nil }
        let key = base64 as NSString
        if let hit = cache.object(forKey: key) { return hit }
        guard let data = Data(base64Encoded: base64, options: .ignoreUnknownCharacters),
              let img = UIImage(data: data) else { return nil }
        cache.setObject(img, forKey: key)
        return img
    }

    /// Les PNG (icônes de programmes) s'affichent comme une icône ; les JPEG (photos, pochettes) en fond.
    static func isIcon(_ base64: String?) -> Bool {
        base64?.hasPrefix("iVBOR") ?? false
    }

    /// Réduit une image choisie dans Photos avant de l'envoyer au PC (le message reste léger).
    static func encodeJPEG(_ data: Data, maxSide: CGFloat, quality: CGFloat = 0.8) -> String? {
        guard let img = UIImage(data: data) else { return nil }
        let scale = min(1, maxSide / max(img.size.width, img.size.height, 1))
        let size = CGSize(width: max(1, (img.size.width * scale).rounded()), height: max(1, (img.size.height * scale).rounded()))
        let format = UIGraphicsImageRendererFormat.default()
        format.scale = 1
        let resized = UIGraphicsImageRenderer(size: size, format: format).image { _ in
            img.draw(in: CGRect(origin: .zero, size: size))
        }
        return resized.jpegData(compressionQuality: quality)?.base64EncodedString()
    }
}

/// Icône d'un bouton : symbole SF (« play.fill »), emoji ou texte
struct DeckIcon: View {
    let icon: String
    let size: CGFloat

    var body: some View {
        if UIImage(systemName: icon) != nil {
            Image(systemName: icon).font(.system(size: size, weight: .medium))
        } else {
            Text(icon).font(.system(size: size * 1.05))
        }
    }
}

func formatTime(_ seconds: Double) -> String {
    let s = max(0, Int(seconds.rounded(.down)))
    if s >= 3600 { return String(format: "%d:%02d:%02d", s / 3600, (s / 60) % 60, s % 60) }
    return String(format: "%d:%02d", s / 60, s % 60)
}
