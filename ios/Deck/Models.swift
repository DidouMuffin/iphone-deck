import Foundation

// MARK: - Mise en page envoyée par le PC (message « layout »)

struct DeckLayout: Codable, Equatable {
    var cols: Int
    var rows: Int
    var page: Int
    var brightness: Double?
    var glass: Bool?
    var haptics: Bool?
    var autoStream: Bool?
    var wallpaper: String?
    var wallpaperColor: String?
    var pages: [DeckPage]

    static let empty = DeckLayout(cols: 5, rows: 3, page: 0, brightness: nil, glass: nil, haptics: nil,
                                  autoStream: nil, wallpaper: nil, wallpaperColor: nil, pages: [])
}

struct DeckPage: Codable, Equatable {
    var name: String
    var hidden: Bool?
    var buttons: [DeckButton?]
}

struct DeckButton: Codable, Equatable, Identifiable {
    var id: String
    var label: String?
    var icon: String?
    var color: String?
    var background: String?
    var on: Bool?
    /// Image (JPEG = photo ou pochette affichée en fond, PNG = icône de programme), en base64
    var image: String?
    /// Le bouton a une action pour le double appui
    var double: Bool?
}

// MARK: - Infos en direct

struct MediaState: Equatable {
    var has = false
    var playing = false
    var title = ""
    var artist = ""
    var album = ""
    var app = ""
    var pos: Double = 0
    var dur: Double = 0
    var volume: Double?
    var muted = false
    var source = "none"
    var coverId = 0
    var receivedAt = Date()

    /// Position estimée maintenant (le PC n'envoie pas la position à chaque seconde)
    func position(at now: Date) -> Double {
        var p = pos
        if playing { p += now.timeIntervalSince(receivedAt) }
        if dur > 0 { p = min(p, dur) }
        return max(0, p)
    }
}

struct ObsAudio: Equatable, Identifiable {
    var name: String
    var kind: String
    var vol: Double
    var muted: Bool
    var id: String { name }
}

struct ObsSource: Equatable, Identifiable {
    var id: Int
    var name: String
    var on: Bool
}

struct ObsState: Equatable {
    var running = false
    var connected = false
    var live = false
    var rec = false
    var recPaused = false
    var liveMs: Double = 0
    var recMs: Double = 0
    var scene = ""
    var scenes: [String] = []
    var sources: [ObsSource] = []
    var audio: [ObsAudio] = []
    var error: String?
    var receivedAt = Date()
}

struct AppItem: Identifiable, Equatable {
    var name: String
    var path: String
    var icon: String?
    var id: String { path }
}

struct Toast: Identifiable, Equatable {
    let id = UUID()
    var text: String
    var error: Bool
}

// MARK: - JSON libre (pour modifier la config sans rien perdre)

enum JSONValue: Codable, Equatable {
    case string(String)
    case number(Double)
    case bool(Bool)
    case object([String: JSONValue])
    case array([JSONValue])
    case null

    init(from decoder: Decoder) throws {
        let c = try decoder.singleValueContainer()
        if c.decodeNil() { self = .null }
        else if let b = try? c.decode(Bool.self) { self = .bool(b) }
        else if let n = try? c.decode(Double.self) { self = .number(n) }
        else if let s = try? c.decode(String.self) { self = .string(s) }
        else if let a = try? c.decode([JSONValue].self) { self = .array(a) }
        else if let o = try? c.decode([String: JSONValue].self) { self = .object(o) }
        else { throw DecodingError.dataCorruptedError(in: c, debugDescription: "JSON inattendu") }
    }

    func encode(to encoder: Encoder) throws {
        var c = encoder.singleValueContainer()
        switch self {
        case .string(let s): try c.encode(s)
        case .number(let n): try c.encode(n)
        case .bool(let b): try c.encode(b)
        case .object(let o): try c.encode(o)
        case .array(let a): try c.encode(a)
        case .null: try c.encodeNil()
        }
    }

    /// Valeur pour JSONSerialization (les nombres entiers restent entiers : le PC attend « 5 », pas « 5.0 »)
    var any: Any {
        switch self {
        case .string(let s): return s
        case .number(let n):
            if n.rounded() == n && abs(n) < 1e15 { return Int(n) }
            return n
        case .bool(let b): return b
        case .object(let o): return o.mapValues { $0.any }
        case .array(let a): return a.map { $0.any }
        case .null: return NSNull()
        }
    }

    var stringValue: String? { if case .string(let s) = self { return s }; return nil }
    var numberValue: Double? { if case .number(let n) = self { return n }; return nil }
    var boolValue: Bool? { if case .bool(let b) = self { return b }; return nil }
    var objectValue: [String: JSONValue]? { if case .object(let o) = self { return o }; return nil }
    var arrayValue: [JSONValue]? { if case .array(let a) = self { return a }; return nil }
}

// MARK: - Config modifiable depuis l'iPhone (copie fidèle de config.json)

/// Accès simple aux champs d'un objet JSON : une valeur vide retire le champ.
protocol RawJSONObject {
    var raw: [String: JSONValue] { get set }
}

extension RawJSONObject {
    func str(_ key: String) -> String? { raw[key]?.stringValue }
    func flag(_ key: String, _ def: Bool = false) -> Bool { raw[key]?.boolValue ?? def }
    func num(_ key: String) -> Double? { raw[key]?.numberValue }

    mutating func setStr(_ key: String, _ value: String?) {
        if let v = value, !v.isEmpty { raw[key] = .string(v) } else { raw.removeValue(forKey: key) }
    }

    mutating func setFlag(_ key: String, _ value: Bool, removeWhenFalse: Bool = false) {
        if !value && removeWhenFalse { raw.removeValue(forKey: key) } else { raw[key] = .bool(value) }
    }

    mutating func setNum(_ key: String, _ value: Double) { raw[key] = .number(value) }
}

struct ButtonDraft: Equatable, RawJSONObject {
    var raw: [String: JSONValue]

    init(raw: [String: JSONValue] = [:]) { self.raw = raw }

    /// Bouton vide proposé quand on touche une case libre
    static func newButton() -> ButtonDraft {
        ButtonDraft(raw: ["label": .string("Nouveau"), "icon": .string("star.fill")])
    }

    var label: String? { get { str("label") } set { setStr("label", newValue) } }
    var icon: String? { get { str("icon") } set { setStr("icon", newValue) } }
    var color: String? { get { str("color") } set { setStr("color", newValue) } }
    var background: String? { get { str("background") } set { setStr("background", newValue) } }
    var backgroundOn: String? { get { str("backgroundOn") } set { setStr("backgroundOn", newValue) } }
    var iconOn: String? { get { str("iconOn") } set { setStr("iconOn", newValue) } }
    var labelOn: String? { get { str("labelOn") } set { setStr("labelOn", newValue) } }
    var image: String? { get { str("image") } set { setStr("image", newValue) } }
    var show: String? { get { str("show") } set { setStr("show", newValue) } }
    var islet: String? { get { str("islet") } set { setStr("islet", newValue) } }
    var toggle: Bool { get { flag("toggle") } set { setFlag("toggle", newValue, removeWhenFalse: true) } }
    var action: JSONValue? { get { raw["action"] } set { raw["action"] = newValue } }
    var longAction: JSONValue? { get { raw["longAction"] } set { raw["longAction"] = newValue } }
    var doubleAction: JSONValue? { get { raw["doubleAction"] } set { raw["doubleAction"] = newValue } }

    /// Aperçu affiché dans la grille pendant la modification
    func preview(id: String) -> DeckButton {
        DeckButton(id: id, label: label, icon: icon, color: color, background: background,
                   on: false, image: image, double: doubleAction != nil ? true : nil)
    }
}

struct EditPage: Equatable, Identifiable, RawJSONObject {
    let id = UUID()
    var raw: [String: JSONValue]
    var buttons: [ButtonDraft?]

    init(raw: [String: JSONValue]) {
        self.raw = raw
        buttons = (raw["buttons"]?.arrayValue ?? []).map { v in v.objectValue.map { ButtonDraft(raw: $0) } }
    }

    static func == (a: EditPage, b: EditPage) -> Bool { a.raw == b.raw && a.buttons == b.buttons }

    var name: String { get { str("name") ?? "Page" } set { setStr("name", newValue) } }
    var hidden: Bool { get { flag("hidden") } set { setFlag("hidden", newValue, removeWhenFalse: true) } }

    func toRaw() -> [String: JSONValue] {
        var r = raw
        // les cases vides en fin de page sont inutiles
        var list = buttons
        while let last = list.last, last == nil { list.removeLast() }
        r["buttons"] = .array(list.map { $0.map { JSONValue.object($0.raw) } ?? .null })
        return r
    }
}

struct EditConfig: Equatable, RawJSONObject {
    var raw: [String: JSONValue]
    var pages: [EditPage]

    init(raw: [String: JSONValue]) {
        self.raw = raw
        pages = (raw["pages"]?.arrayValue ?? []).compactMap { $0.objectValue }.map { EditPage(raw: $0) }
        if pages.isEmpty { pages = [EditPage(raw: ["name": .string("Principal"), "buttons": .array([])])] }
    }

    var cols: Int { get { Int(num("cols") ?? 5) } set { setNum("cols", Double(min(max(newValue, 1), 8))) } }
    var rows: Int { get { Int(num("rows") ?? 3) } set { setNum("rows", Double(min(max(newValue, 1), 6))) } }
    var brightness: Double { get { num("brightness") ?? 0.8 } set { setNum("brightness", (newValue * 100).rounded() / 100) } }
    var sleepOnLock: Bool { get { flag("sleepOnLock", true) } set { setFlag("sleepOnLock", newValue) } }
    var glass: Bool { get { flag("glass", true) } set { setFlag("glass", newValue) } }
    var haptics: Bool { get { flag("haptics", true) } set { setFlag("haptics", newValue) } }
    var autoStream: Bool { get { flag("autoStream", true) } set { setFlag("autoStream", newValue) } }
    var wallpaper: String? { get { str("wallpaper") } set { setStr("wallpaper", newValue) } }
    var wallpaperColor: String? { get { str("wallpaperColor") } set { setStr("wallpaperColor", newValue) } }
    var obsPort: Int { get { Int(num("obsPort") ?? 0) } set { setNum("obsPort", Double(max(0, newValue))) } }

    var cellsPerPage: Int { cols * rows }

    /// Objet prêt pour JSONSerialization (message « saveConfig »)
    func toJSON() -> [String: Any] {
        var r = raw
        r["pages"] = .array(pages.map { .object($0.toRaw()) })
        return (JSONValue.object(r).any as? [String: Any]) ?? [:]
    }

    /// Case d'une page (nil si vide ou hors de la page)
    func button(_ page: Int, _ index: Int) -> ButtonDraft? {
        guard pages.indices.contains(page), pages[page].buttons.indices.contains(index) else { return nil }
        return pages[page].buttons[index]
    }

    mutating func setButton(_ page: Int, _ index: Int, _ button: ButtonDraft?) {
        guard pages.indices.contains(page), index >= 0 else { return }
        while pages[page].buttons.count <= index { pages[page].buttons.append(nil) }
        pages[page].buttons[index] = button
    }

    /// Échange deux cases (glisser-déposer), y compris entre deux pages
    mutating func swap(_ a: (page: Int, index: Int), _ b: (page: Int, index: Int)) {
        let first = button(a.page, a.index)
        let second = button(b.page, b.index)
        setButton(a.page, a.index, second)
        setButton(b.page, b.index, first)
    }
}
