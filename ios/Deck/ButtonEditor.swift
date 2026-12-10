import SwiftUI
import PhotosUI

// MARK: - Modifier un bouton

struct ButtonEditor: View {
    @EnvironmentObject var model: DeckModel
    @Environment(\.dismiss) var dismiss
    let ref: CellRef
    @State var button: ButtonDraft
    @State var photoItem: PhotosPickerItem?

    init(ref: CellRef, initial: ButtonDraft) {
        self.ref = ref
        _button = State(initialValue: initial)
    }

    static let symbols = [
        "play.fill", "pause.fill", "forward.fill", "backward.fill", "speaker.wave.3.fill", "speaker.slash.fill",
        "mic.fill", "mic.slash.fill", "video.fill", "camera.fill", "record.circle", "dot.radiowaves.left.and.right",
        "gamecontroller.fill", "globe", "folder.fill", "doc.fill", "terminal.fill", "keyboard",
        "lock.fill", "moon.fill", "sun.max.fill", "bolt.fill", "star.fill", "heart.fill",
        "music.note", "headphones", "message.fill", "envelope.fill", "phone.fill", "bell.fill",
        "timer", "clock.fill", "cpu", "memorychip", "chart.bar.fill", "gearshape.fill",
        "chevron.left.2", "chevron.right.2", "house.fill", "magnifyingglass", "scissors", "paintbrush.fill",
    ]

    static let shows: [(String, String)] = [
        ("", "Rien (libellé fixe)"), ("clock", "Heure"), ("date", "Date"), ("cpu", "Processeur (%)"),
        ("ram", "Mémoire (%)"), ("volume", "Volume du PC"), ("media", "Titre en cours"), ("cover", "Pochette en cours"),
        ("playing", "Lecture en cours (allumé)"), ("obs.live", "OBS : en direct"), ("obs.rec", "OBS : enregistrement"),
        ("obs.scene", "OBS : scène active"), ("obs.mute", "OBS : micro coupé"),
    ]

    var body: some View {
        NavigationStack {
            HStack(alignment: .top, spacing: 0) {
                // aperçu
                VStack(spacing: 12) {
                    DeckTile(button: button.preview(id: "edit-\(ref.page)-\(ref.index)"))
                        .frame(width: 110, height: 110)
                    Text("Aperçu").font(.caption).foregroundStyle(.secondary)
                }
                .padding(20)
                .frame(width: 160)

                Form {
                    Section("Apparence") {
                        TextField("Libellé", text: str(\.label))
                        HStack {
                            TextField("Icône (symbole SF ou emoji)", text: str(\.icon))
                            if let icon = button.icon, !icon.isEmpty {
                                DeckIcon(icon: icon, size: 18).frame(width: 28)
                            }
                        }
                        ScrollView(.horizontal, showsIndicators: false) {
                            HStack(spacing: 6) {
                                ForEach(Self.symbols, id: \.self) { s in
                                    Button { button.icon = s } label: {
                                        Image(systemName: s)
                                            .font(.system(size: 16))
                                            .frame(width: 34, height: 34)
                                            .background(RoundedRectangle(cornerRadius: 8)
                                                .fill(button.icon == s ? Color.accentColor.opacity(0.4) : Color.white.opacity(0.08)))
                                    }
                                    .buttonStyle(.plain)
                                }
                            }
                        }
                        colorRow("Couleur du bouton", key: \.background)
                        ColorPicker("Couleur du texte", selection: Binding(
                            get: { Color(hex: button.color) ?? .white },
                            set: { button.color = $0.hexString }), supportsOpacity: false)
                        PhotosPicker(selection: $photoItem, matching: .images) {
                            Label(button.image == nil ? "Mettre une image" : "Changer l'image", systemImage: "photo")
                        }
                        if button.image != nil {
                            Button("Retirer l'image", role: .destructive) { button.image = nil }
                        }
                    }

                    Section {
                        ActionEditor(action: $button.action, onPickApp: appPicked)
                    } header: { Text("Appui") }

                    Section {
                        ActionEditor(action: $button.longAction, onPickApp: nil)
                    } header: { Text("Appui long") } footer: {
                        Text("Facultatif. Sans action, un appui long fait comme un appui simple.")
                    }

                    Section {
                        ActionEditor(action: $button.doubleAction, onPickApp: nil)
                    } header: { Text("Double appui") } footer: {
                        Text("Facultatif. Avec un double appui, l'appui simple part après un court délai (¼ s).")
                    }

                    Section("Infos en direct") {
                        Picker("Afficher", selection: str(\.show)) {
                            ForEach(Self.shows.indices, id: \.self) { i in
                                Text(Self.shows[i].1).tag(Self.shows[i].0)
                            }
                        }
                        Toggle("Interrupteur (allumé / éteint)", isOn: $button.toggle)
                        if button.toggle {
                            colorRow("Couleur allumé", key: \.backgroundOn)
                            TextField("Libellé allumé (facultatif)", text: str(\.labelOn))
                        }
                    }

                    Section {
                        Button("Supprimer ce bouton", role: .destructive) {
                            model.editConfig?.setButton(ref.page, ref.index, nil)
                            dismiss()
                        }
                    }
                }
            }
            .navigationTitle("Bouton")
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .cancellationAction) {
                    Button("Annuler") { dismiss() }
                }
                ToolbarItem(placement: .confirmationAction) {
                    Button("OK") {
                        model.editConfig?.setButton(ref.page, ref.index, button)
                        model.haptic(.light)
                        dismiss()
                    }
                    .fontWeight(.semibold)
                }
            }
        }
        .onChange(of: photoItem) { item in
            guard let item = item else { return }
            Task {
                if let data = try? await item.loadTransferable(type: Data.self),
                   let b64 = DeckImageCache.encodeJPEG(data, maxSide: 256) {
                    button.image = b64
                } else {
                    model.showToast("Image illisible", error: true)
                }
                photoItem = nil
            }
        }
    }

    /// Programme choisi dans la liste du PC : on reprend son nom et son icône si le bouton n'en a pas
    private func appPicked(_ app: AppItem) {
        if button.label == nil || button.label == "Nouveau" { button.label = app.name }
        if let icon = app.icon, button.image == nil || DeckImageCache.isIcon(button.image) {
            button.image = icon
        }
    }

    private func str(_ keyPath: WritableKeyPath<ButtonDraft, String?>) -> Binding<String> {
        Binding(get: { button[keyPath: keyPath] ?? "" },
                set: { button[keyPath: keyPath] = $0.isEmpty ? nil : $0 })
    }

    private func colorRow(_ title: String, key: WritableKeyPath<ButtonDraft, String?>) -> some View {
        VStack(alignment: .leading, spacing: 8) {
            ColorPicker(title, selection: Binding(
                get: { Color(hex: button[keyPath: key]) ?? DeckPalette.color(for: "edit-\(ref.page)-\(ref.index)") },
                set: { button[keyPath: key] = $0.hexString }), supportsOpacity: false)
            ScrollView(.horizontal, showsIndicators: false) {
                HStack(spacing: 8) {
                    Button { button[keyPath: key] = nil } label: {
                        Text("Auto").font(.caption.weight(.semibold))
                            .frame(width: 44, height: 26)
                            .background(Capsule().fill(Color.white.opacity(button[keyPath: key] == nil ? 0.35 : 0.1)))
                    }
                    .buttonStyle(.plain)
                    ForEach(DeckPalette.hex, id: \.self) { hex in
                        Button { button[keyPath: key] = hex } label: {
                            Circle().fill(Color(hex: hex) ?? .gray)
                                .frame(width: 26, height: 26)
                                .overlay(Circle().stroke(Color.white, lineWidth: button[keyPath: key] == hex ? 2 : 0))
                        }
                        .buttonStyle(.plain)
                    }
                }
            }
        }
    }
}

// MARK: - Modifier une action

enum ActionKind: String, CaseIterable, Identifiable {
    case none, launch, hotkey, media, text, url, page, obs, islet, volume, lock, delay, powershell, macro, other
    var id: String { rawValue }

    var title: String {
        switch self {
        case .none: return "Aucune"
        case .launch: return "Ouvrir un programme"
        case .hotkey: return "Raccourci clavier"
        case .media: return "Touche multimédia"
        case .text: return "Taper un texte"
        case .url: return "Ouvrir un lien"
        case .page: return "Changer de page"
        case .obs: return "OBS"
        case .islet: return "Islet"
        case .volume: return "Volume du PC"
        case .lock: return "Verrouiller le PC"
        case .delay: return "Pause (macro)"
        case .powershell: return "Commande PowerShell"
        case .macro: return "Macro (plusieurs actions)"
        case .other: return "Avancée (config.json)"
        }
    }

    static func of(_ v: JSONValue?) -> ActionKind {
        guard let v = v else { return .none }
        if case .null = v { return .none }
        if v.arrayValue != nil { return .macro }
        guard let type = v.objectValue?["type"]?.stringValue?.lowercased() else { return .other }
        return ActionKind(rawValue: type) ?? .other
    }

    /// Action de départ quand on choisit ce type
    func template(from old: JSONValue?) -> JSONValue? {
        func obj(_ d: [String: JSONValue]) -> JSONValue { .object(d.merging(["type": .string(rawValue)]) { _, new in new }) }
        switch self {
        case .none: return nil
        case .launch: return obj(["path": .string("")])
        case .hotkey: return obj(["keys": .string("CTRL+SHIFT+M")])
        case .media: return obj(["key": .string("playpause")])
        case .text: return obj(["text": .string("")])
        case .url: return obj(["url": .string("https://")])
        case .page: return obj(["to": .string("next")])
        case .obs: return obj(["do": .string("toggleStream")])
        case .islet: return obj(["do": .string("playpause")])
        case .volume: return obj(["delta": .number(5)])
        case .lock: return obj([:])
        case .delay: return obj(["ms": .number(300)])
        case .powershell: return obj(["command": .string("")])
        case .macro:
            if let o = old, o.objectValue != nil { return .array([o]) }
            return .array([])
        case .other: return old
        }
    }
}

struct ActionEditor: View {
    @EnvironmentObject var model: DeckModel
    @Binding var action: JSONValue?
    var allowMacro = true
    var onPickApp: ((AppItem) -> Void)?
    @State var pickingApp = false

    private var kind: ActionKind { ActionKind.of(action) }

    private var kinds: [ActionKind] {
        ActionKind.allCases.filter { k in
            (allowMacro || k != .macro) && (k != .other || kind == .other) && (k != .delay || !allowMacro || kind == .delay)
        }
    }

    var body: some View {
        Picker("Action", selection: Binding(get: { kind }, set: { action = $0.template(from: action) })) {
            ForEach(kinds) { k in Text(k.title).tag(k) }
        }
        fields
    }

    @ViewBuilder
    private var fields: some View {
        switch kind {
        case .none, .lock:
            EmptyView()
        case .launch:
            Button {
                pickingApp = true
            } label: { Label("Choisir un programme du PC", systemImage: "square.grid.2x2") }
            .sheet(isPresented: $pickingApp) {
                AppPicker { app in
                    action = .object(["type": .string("launch"), "path": .string(app.path)])
                    onPickApp?(app)
                }
                .environmentObject(model)
            }
            TextField("Chemin (ex. notepad.exe)", text: field("path"))
                .textInputAutocapitalization(.never).autocorrectionDisabled()
            TextField("Arguments (facultatif)", text: field("args"))
                .textInputAutocapitalization(.never).autocorrectionDisabled()
        case .hotkey:
            TextField("Touches, ex. CTRL+SHIFT+M", text: field("keys"))
                .textInputAutocapitalization(.characters).autocorrectionDisabled()
            ScrollView(.horizontal, showsIndicators: false) {
                HStack(spacing: 6) {
                    ForEach(["CTRL+C", "CTRL+V", "CTRL+Z", "ALT+TAB", "ALT+F4", "WIN+D", "WIN+SHIFT+S", "CTRL+SHIFT+ESC", "F13", "F14", "F15"], id: \.self) { k in
                        Button(k) { put("keys", .string(k)) }
                            .font(.caption.weight(.semibold))
                            .buttonStyle(.bordered)
                    }
                }
            }
        case .media:
            Picker("Touche", selection: field("key")) {
                Text("Lecture / pause").tag("playpause")
                Text("Suivant").tag("next")
                Text("Précédent").tag("previous")
                Text("Stop").tag("stop")
                Text("Volume +").tag("volumeup")
                Text("Volume -").tag("volumedown")
                Text("Muet").tag("mute")
            }
        case .text:
            TextField("Texte à taper", text: field("text"), axis: .vertical)
        case .url:
            TextField("https://…", text: field("url"))
                .keyboardType(.URL).textInputAutocapitalization(.never).autocorrectionDisabled()
        case .page:
            Picker("Aller à", selection: field("to")) {
                Text("Page suivante").tag("next")
                Text("Page précédente").tag("prev")
                Text("Retour (page d'avant)").tag("back")
                ForEach(model.editConfig?.pages ?? []) { p in
                    Text(p.hidden ? "📁 \(p.name)" : p.name).tag(p.name)
                }
                if !pageTargets.contains(field("to").wrappedValue) {
                    Text(field("to").wrappedValue).tag(field("to").wrappedValue)
                }
            }
        case .obs:
            Picker("Commande", selection: field("do")) {
                Text("Démarrer / arrêter le stream").tag("toggleStream")
                Text("Démarrer / arrêter l'enregistrement").tag("toggleRecord")
                Text("Pause de l'enregistrement").tag("pauseRecord")
                Text("Marqueur (chapitre)").tag("marker")
                Text("Sauver le replay").tag("replay")
                Text("Caméra virtuelle").tag("virtualcam")
                Text("Changer de scène").tag("scene")
                Text("Afficher / masquer une source").tag("source")
                Text("Couper un son").tag("mute")
            }
            switch field("do").wrappedValue {
            case "scene", "source":
                TextField(field("do").wrappedValue == "scene" ? "Nom de la scène" : "Nom de la source", text: field("name"))
                let names = field("do").wrappedValue == "scene" ? model.obs.scenes : model.obs.sources.map(\.name)
                if !names.isEmpty {
                    ScrollView(.horizontal, showsIndicators: false) {
                        HStack(spacing: 6) {
                            ForEach(names, id: \.self) { n in
                                Button(n) { put("name", .string(n)) }.font(.caption).buttonStyle(.bordered)
                            }
                        }
                    }
                }
            case "mute":
                Picker("Entrée", selection: field("input")) {
                    Text("Micro").tag("mic")
                    Text("Son du bureau").tag("desktop")
                    ForEach(model.obs.audio) { a in Text(a.name).tag(a.name) }
                    if field("input").wrappedValue.isEmpty { Text("Micro (par défaut)").tag("") }
                }
            default:
                EmptyView()
            }
        case .islet:
            Picker("Commande", selection: field("do")) {
                Text("Lecture / pause").tag("playpause")
                Text("Suivant").tag("next")
                Text("Précédent").tag("previous")
                Text("J'aime").tag("like")
                Text("Aléatoire").tag("shuffle")
                Text("Répéter").tag("repeat")
                Text("Ouvrir / fermer l'île").tag("toggle")
                Text("Grande île").tag("big")
                Text("Recherche").tag("search")
                Text("Minuteur").tag("timer")
                Text("Remise à zéro du minuteur").tag("timerreset")
                Text("Ouvrir une page").tag("page")
                Text("Scène OBS (via Islet)").tag("scene")
            }
            switch field("do").wrappedValue {
            case "timer":
                Stepper("Minutes : \(Int(number("minutes", 10)))", value: numberBinding("minutes", 10), in: 1...180)
            case "page":
                Picker("Page", selection: field("page")) {
                    Text("Musique").tag("music")
                    Text("Vinyles").tag("vinyl")
                    Text("Films").tag("films")
                    Text("Tableau de bord").tag("dash")
                    if field("page").wrappedValue.isEmpty { Text("—").tag("") }
                }
            case "scene":
                TextField("Nom de la scène OBS", text: field("name"))
            default:
                EmptyView()
            }
        case .volume:
            Picker("Effet", selection: Binding(get: { volumeMode }, set: setVolumeMode)) {
                Text("Monter").tag("up")
                Text("Baisser").tag("down")
                Text("Régler à").tag("set")
                Text("Couper / rétablir").tag("mute")
            }
            switch volumeMode {
            case "up", "down":
                Stepper("De \(Int(abs(number("delta", 5)))) %", value: Binding(
                    get: { abs(number("delta", 5)) },
                    set: { put("delta", .number(volumeMode == "down" ? -$0 : $0)) }), in: 1...50)
            case "set":
                Stepper("À \(Int(number("set", 30))) %", value: numberBinding("set", 30), in: 0...100, step: 5)
            default:
                EmptyView()
            }
        case .delay:
            Stepper("\(Int(number("ms", 300))) ms", value: numberBinding("ms", 300), in: 50...10000, step: 50)
        case .powershell:
            TextField("Commande", text: field("command"), axis: .vertical)
                .textInputAutocapitalization(.never).autocorrectionDisabled()
        case .macro:
            NavigationLink {
                MacroEditor(steps: Binding(
                    get: { action?.arrayValue ?? [] },
                    set: { action = .array($0) }))
            } label: {
                Text("Étapes : \(action?.arrayValue?.count ?? 0)")
            }
        case .other:
            Text("Cette action se règle dans config.json sur le PC. Elle est gardée telle quelle.")
                .font(.footnote).foregroundStyle(.secondary)
        }
    }

    private var pageTargets: [String] {
        ["next", "prev", "back"] + (model.editConfig?.pages.map(\.name) ?? [])
    }

    // MARK: champs de l'objet JSON

    private func put(_ key: String, _ value: JSONValue?) {
        var o = action?.objectValue ?? ["type": .string(kind.rawValue)]
        if let v = value { o[key] = v } else { o.removeValue(forKey: key) }
        action = .object(o)
    }

    private func field(_ key: String) -> Binding<String> {
        Binding(get: {
            switch action?.objectValue?[key] {
            case .string(let s)?: return s
            case .number(let n)?: return n.rounded() == n ? String(Int(n)) : String(n)
            default: return ""
            }
        }, set: { v in
            put(key, v.isEmpty ? nil : .string(v))
        })
    }

    private func number(_ key: String, _ fallback: Double) -> Double {
        action?.objectValue?[key]?.numberValue ?? fallback
    }

    private func numberBinding(_ key: String, _ fallback: Double) -> Binding<Double> {
        Binding(get: { number(key, fallback) }, set: { put(key, .number($0)) })
    }

    private var volumeMode: String {
        let o = action?.objectValue
        if o?["mute"] != nil { return "mute" }
        if o?["set"] != nil { return "set" }
        return (o?["delta"]?.numberValue ?? 5) < 0 ? "down" : "up"
    }

    private func setVolumeMode(_ mode: String) {
        var o: [String: JSONValue] = ["type": .string("volume")]
        switch mode {
        case "down": o["delta"] = .number(-5)
        case "set": o["set"] = .number(30)
        case "mute": o["mute"] = .string("toggle")   // sans vrai/faux : bascule
        default: o["delta"] = .number(5)
        }
        action = .object(o)
    }
}

/// Liste d'étapes d'une macro (pause possible entre deux actions)
struct MacroEditor: View {
    @EnvironmentObject var model: DeckModel
    @Binding var steps: [JSONValue]

    var body: some View {
        Form {
            ForEach(steps.indices, id: \.self) { i in
                Section {
                    AnyView(ActionEditor(action: stepBinding(i), allowMacro: false, onPickApp: nil))
                    Button("Retirer cette étape", role: .destructive) {
                        guard steps.indices.contains(i) else { return }
                        steps.remove(at: i)
                    }
                } header: { Text("Étape \(i + 1)") }
            }
            Section {
                Button { steps.append(.object(["type": .string("hotkey"), "keys": .string("CTRL+C")])) } label: {
                    Label("Ajouter une action", systemImage: "plus")
                }
                Button { steps.append(.object(["type": .string("delay"), "ms": .number(300)])) } label: {
                    Label("Ajouter une pause", systemImage: "hourglass")
                }
            } footer: {
                Text("Les étapes s'enchaînent dans l'ordre, sur le PC.")
            }
        }
        .navigationTitle("Macro")
    }

    private func stepBinding(_ i: Int) -> Binding<JSONValue?> {
        Binding(get: { steps.indices.contains(i) ? steps[i] : nil },
                set: { v in
                    guard steps.indices.contains(i) else { return }
                    if let v = v { steps[i] = v } else { steps.remove(at: i) }
                })
    }
}

// MARK: - Choisir un programme du PC

struct AppPicker: View {
    @EnvironmentObject var model: DeckModel
    @Environment(\.dismiss) var dismiss
    let onPick: (AppItem) -> Void
    @State var search = ""

    private var filtered: [AppItem] {
        let q = search.trimmingCharacters(in: .whitespaces)
        guard !q.isEmpty else { return model.apps }
        return model.apps.filter { $0.name.localizedCaseInsensitiveContains(q) }
    }

    var body: some View {
        NavigationStack {
            List {
                if model.apps.isEmpty && model.appsLoading {
                    HStack { ProgressView(); Text("Recherche des programmes sur le PC…") }
                } else if model.apps.isEmpty {
                    Text("Aucun programme reçu. Vérifiez la connexion puis touchez ↻.").foregroundStyle(.secondary)
                }
                ForEach(filtered) { app in
                    Button {
                        onPick(app)
                        model.haptic(.light)
                        dismiss()
                    } label: {
                        HStack(spacing: 12) {
                            if let img = DeckImageCache.image(app.icon) {
                                Image(uiImage: img).resizable().interpolation(.high).frame(width: 30, height: 30)
                            } else {
                                Image(systemName: "app.dashed").font(.system(size: 22)).frame(width: 30, height: 30)
                            }
                            Text(app.name).foregroundStyle(.primary)
                        }
                    }
                }
                if model.appsLoading && !model.apps.isEmpty {
                    HStack { ProgressView(); Text("\(model.apps.count) / \(model.appsTotal)") }
                }
            }
            .searchable(text: $search, placement: .navigationBarDrawer(displayMode: .always), prompt: "Rechercher")
            .navigationTitle("Programmes du PC")
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .cancellationAction) { Button("Fermer") { dismiss() } }
                ToolbarItem(placement: .primaryAction) {
                    Button { model.requestApps(refresh: true) } label: { Image(systemName: "arrow.clockwise") }
                        .disabled(model.appsLoading)
                }
            }
        }
        .onAppear {
            if model.apps.isEmpty { model.requestApps() }
        }
    }
}
