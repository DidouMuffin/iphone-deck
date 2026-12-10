import SwiftUI
import PhotosUI

extension DeckModel {
    /// Lien entre un champ de la config en cours de modification et un contrôle de l'écran
    func cfg<T>(_ keyPath: WritableKeyPath<EditConfig, T>, _ fallback: T) -> Binding<T> {
        Binding(get: { self.editConfig?[keyPath: keyPath] ?? fallback },
                set: { self.editConfig?[keyPath: keyPath] = $0 })
    }
}

/// Réglages : tout se modifie ici puis s'enregistre dans config.json sur le PC
struct SettingsView: View {
    @EnvironmentObject var model: DeckModel
    @State var path = NavigationPath()
    @State var wallpaperItem: PhotosPickerItem?
    @State var obsPassword = ""
    @State var obsPortText = ""

    var body: some View {
        NavigationStack(path: $path) {
            Group {
                if model.editConfig != nil {
                    form
                } else {
                    VStack(spacing: 12) {
                        ProgressView()
                        Text(model.connected ? "Lecture de la configuration du PC…" : "Branchez l'iPhone au PC pour modifier les réglages")
                            .font(.footnote).opacity(0.7)
                        if model.connected {
                            Button("Réessayer") { model.requestConfig() }
                        }
                    }
                    .foregroundStyle(.white)
                }
            }
            .navigationTitle("Réglages")
            .navigationBarTitleDisplayMode(.inline)
            .toolbar { toolbar }
            .navigationDestination(for: Int.self) { index in
                PageEditor(pageIndex: index)
            }
        }
        .onAppear {
            if model.editConfig == nil { model.requestConfig() }
        }
    }

    @ToolbarContentBuilder
    private var toolbar: some ToolbarContent {
        ToolbarItem(placement: .navigationBarLeading) {
            if model.hasUnsavedChanges {
                Button("Annuler") {
                    model.discardChanges()
                    if let b = model.editConfig?.brightness { model.previewBrightness(b) }
                }
            }
        }
        ToolbarItem(placement: .navigationBarTrailing) {
            if model.saving {
                ProgressView()
            } else {
                Button {
                    model.saveConfig()
                } label: {
                    Label("Enregistrer sur le PC", systemImage: "square.and.arrow.down.fill")
                        .labelStyle(.titleAndIcon)
                }
                .fontWeight(.semibold)
                .disabled(!model.hasUnsavedChanges || !model.connected)
            }
        }
    }

    private var form: some View {
        Form {
            if let err = model.saveError {
                Section {
                    Label(err, systemImage: "exclamationmark.triangle.fill").foregroundStyle(.red)
                }
            }

            Section {
                ForEach(Array((model.editConfig?.pages ?? []).enumerated()), id: \.element.id) { index, page in
                    NavigationLink(value: index) {
                        HStack {
                            Image(systemName: page.hidden ? "folder.fill" : "rectangle.grid.3x2.fill")
                                .foregroundStyle(page.hidden ? Color.yellow : Color.blue)
                            Text(page.name)
                            Spacer()
                            Text("\(page.buttons.compactMap { $0 }.count) boutons")
                                .font(.footnote).foregroundStyle(.secondary)
                        }
                    }
                }
                .onDelete { offsets in
                    guard (model.editConfig?.pages.count ?? 0) > offsets.count else { return }
                    model.editConfig?.pages.remove(atOffsets: offsets)
                }
                .onMove { from, to in
                    model.editConfig?.pages.move(fromOffsets: from, toOffset: to)
                }
                Button {
                    addPage(folder: false)
                } label: { Label("Ajouter une page", systemImage: "plus.rectangle.on.rectangle") }
                Button {
                    addPage(folder: true)
                } label: { Label("Ajouter un dossier", systemImage: "folder.badge.plus") }
            } header: {
                HStack {
                    Text("Pages et boutons")
                    Spacer()
                    SwiftUI.EditButton().font(.footnote)
                }
            } footer: {
                Text("Touchez une page pour modifier ses boutons. Un dossier n'apparaît pas quand on glisse : on l'ouvre avec un bouton « Page » (il s'affiche par-dessus, avec un bouton Retour).")
            }

            Section("Apparence") {
                Toggle("Effet verre (Liquid Glass)", isOn: model.cfg(\.glass, true))
                Toggle("Vibrations", isOn: model.cfg(\.haptics, true))
                ColorPicker("Couleur du fond", selection: Binding(
                    get: { Color(hex: model.editConfig?.wallpaperColor) ?? .black },
                    set: { model.editConfig?.wallpaperColor = $0.hexString }), supportsOpacity: false)
                PhotosPicker(selection: $wallpaperItem, matching: .images) {
                    Label(model.editConfig?.wallpaper == nil ? "Choisir un fond d'écran" : "Changer le fond d'écran",
                          systemImage: "photo.on.rectangle")
                }
                if model.editConfig?.wallpaper != nil || model.editConfig?.wallpaperColor != nil {
                    Button(role: .destructive) {
                        model.editConfig?.wallpaper = nil
                        model.editConfig?.wallpaperColor = nil
                    } label: { Label("Fond par défaut", systemImage: "arrow.uturn.backward") }
                }
            }

            Section("Grille") {
                Stepper("Colonnes : \(model.editConfig?.cols ?? 5)", value: model.cfg(\.cols, 5), in: 1...8)
                Stepper("Lignes : \(model.editConfig?.rows ?? 3)", value: model.cfg(\.rows, 3), in: 1...6)
            }

            Section("Écran") {
                HStack {
                    Image(systemName: "sun.min")
                    Slider(value: model.cfg(\.brightness, 0.8), in: 0.05...1, onEditingChanged: { editing in
                        if !editing, let b = model.editConfig?.brightness { model.previewBrightness(b) }
                    })
                    Image(systemName: "sun.max.fill")
                }
                Toggle("Éteindre l'écran quand le PC est verrouillé", isOn: model.cfg(\.sleepOnLock, true))
            }

            Section {
                Toggle("Passer en mode Stream quand OBS s'ouvre", isOn: model.cfg(\.autoStream, true))
                HStack {
                    Text("Port OBS")
                    Spacer()
                    TextField("auto", text: $obsPortText)
                        .keyboardType(.numberPad)
                        .multilineTextAlignment(.trailing)
                        .frame(width: 90)
                        .onChange(of: obsPortText) { t in
                            model.editConfig?.obsPort = Int(t.filter(\.isNumber)) ?? 0
                        }
                }
                HStack {
                    SecureField("Mot de passe OBS", text: $obsPassword)
                        .textContentType(.password)
                    Button("Envoyer") {
                        model.sendObsPassword(obsPassword)
                        obsPassword = ""
                    }
                    .disabled(obsPassword.isEmpty || !model.connected)
                }
                Button("Oublier le mot de passe enregistré", role: .destructive) {
                    model.sendObsPassword("")
                }
            } header: {
                Text("Stream (OBS)")
            } footer: {
                Text("Sans mot de passe tapé ici, l'agent lit celui d'OBS (obs-websocket) sur le PC. Un mot de passe envoyé est gardé chiffré sur le PC (DPAPI) et n'apparaît jamais dans le journal. Port vide = celui d'OBS (4455).")
            }

            Section {
                Button {
                    model.requestConfig()
                } label: { Label("Recharger depuis le PC (annule les modifications)", systemImage: "arrow.clockwise") }
            } footer: {
                Text("Les modifications ne partent sur le PC qu'avec « Enregistrer ». L'ancien fichier est gardé à côté (config.json.bak).")
            }
        }
        .scrollContentBackground(.hidden)
        .background(Color.black.opacity(0.35))
        .onAppear {
            let p = model.editConfig?.obsPort ?? 0
            obsPortText = p > 0 ? String(p) : ""
        }
        .onChange(of: wallpaperItem) { item in
            guard let item = item else { return }
            Task {
                if let data = try? await item.loadTransferable(type: Data.self),
                   let b64 = DeckImageCache.encodeJPEG(data, maxSide: 1400, quality: 0.72) {
                    model.editConfig?.wallpaper = b64
                } else {
                    model.showToast("Image illisible", error: true)
                }
                wallpaperItem = nil
            }
        }
    }

    private func addPage(folder: Bool) {
        guard var cfg = model.editConfig else { return }
        let n = cfg.pages.count + 1
        var raw: [String: JSONValue] = ["name": .string(folder ? "Dossier \(n)" : "Page \(n)"), "buttons": .array([])]
        if folder { raw["hidden"] = .bool(true) }
        var page = EditPage(raw: raw)
        if folder {
            // un dossier commence avec un bouton Retour
            page.buttons = [ButtonDraft(raw: [
                "label": .string("Retour"), "icon": .string("chevron.left.2"), "background": .string("#3A3F4B"),
                "action": .object(["type": .string("page"), "to": .string("back")]),
            ])]
        }
        cfg.pages.append(page)
        model.editConfig = cfg
        path.append(cfg.pages.count - 1)
    }
}

// MARK: - Une page : grille, glisser-déposer pour réordonner

struct CellRef: Identifiable, Equatable {
    let page: Int
    let index: Int
    var id: String { "\(page)-\(index)" }
}

struct PageEditor: View {
    @EnvironmentObject var model: DeckModel
    let pageIndex: Int
    @State var editing: CellRef?

    private var page: EditPage? {
        guard let cfg = model.editConfig, cfg.pages.indices.contains(pageIndex) else { return nil }
        return cfg.pages[pageIndex]
    }

    var body: some View {
        if let page = page, let cfg = model.editConfig {
            let cells = max(cfg.cellsPerPage, page.buttons.count)
            ScrollView {
                VStack(alignment: .leading, spacing: 14) {
                    HStack(spacing: 12) {
                        TextField("Nom de la page", text: Binding(
                            get: { self.page?.name ?? "" },
                            set: { v in model.editConfig?.pages[pageIndex].name = v }))
                            .font(.system(size: 17, weight: .semibold))
                            .padding(.horizontal, 12).padding(.vertical, 8)
                            .background(RoundedRectangle(cornerRadius: 10).fill(Color.white.opacity(0.08)))
                            .frame(maxWidth: 280)
                        Toggle("Dossier", isOn: Binding(
                            get: { self.page?.hidden ?? false },
                            set: { v in model.editConfig?.pages[pageIndex].hidden = v }))
                            .fixedSize()
                        Spacer()
                    }
                    Text("Touchez une case pour la modifier. Maintenez puis glissez un bouton sur une autre case pour les échanger.")
                        .font(.caption).foregroundStyle(.secondary)

                    LazyVGrid(columns: Array(repeating: GridItem(.flexible(), spacing: 10), count: max(cfg.cols, 1)), spacing: 10) {
                        ForEach(0..<cells, id: \.self) { i in
                            cell(i, button: i < page.buttons.count ? page.buttons[i] : nil, outside: i >= cfg.cellsPerPage)
                        }
                    }
                    .frame(maxWidth: CGFloat(max(cfg.cols, 1)) * 92)
                }
                .padding(16)
            }
            .navigationTitle(page.name)
            .navigationBarTitleDisplayMode(.inline)
            .sheet(item: $editing) { ref in
                ButtonEditor(ref: ref, initial: model.editConfig?.button(ref.page, ref.index) ?? ButtonDraft.newButton())
                    .environmentObject(model)
            }
        } else {
            Text("Page introuvable").foregroundStyle(.secondary)
        }
    }

    @ViewBuilder
    private func cell(_ i: Int, button: ButtonDraft?, outside: Bool) -> some View {
        let shape = RoundedRectangle(cornerRadius: 16, style: .continuous)
        Group {
            if let b = button {
                DeckTile(button: b.preview(id: "edit-\(pageIndex)-\(i)"))
                    .draggable("\(pageIndex):\(i)") {
                        DeckTile(button: b.preview(id: "edit-\(pageIndex)-\(i)"))
                            .frame(width: 70, height: 70)
                            .environmentObject(model)
                    }
            } else {
                shape.strokeBorder(Color.white.opacity(0.25), style: StrokeStyle(lineWidth: 1.5, dash: [5, 4]))
                    .overlay(Image(systemName: "plus").font(.system(size: 18, weight: .semibold)).opacity(0.5))
                    .aspectRatio(1, contentMode: .fit)
            }
        }
        .opacity(outside ? 0.45 : 1)
        .contentShape(shape)
        .onTapGesture {
            model.haptic(.light)
            editing = CellRef(page: pageIndex, index: i)
        }
        .dropDestination(for: String.self) { items, _ in
            guard let item = items.first else { return false }
            let parts = item.split(separator: ":").compactMap { Int($0) }
            guard parts.count == 2 else { return false }
            withAnimation(.spring(response: 0.3, dampingFraction: 0.8)) {
                model.editConfig?.swap((page: parts[0], index: parts[1]), (page: pageIndex, index: i))
            }
            model.haptic(.medium)
            return true
        }
        .contextMenu {
            if let b = button {
                Button { duplicate(b) } label: { Label("Dupliquer", systemImage: "plus.square.on.square") }
                Menu {
                    ForEach(Array((model.editConfig?.pages ?? []).enumerated()), id: \.element.id) { p, pg in
                        if p != pageIndex {
                            Button(pg.name) { move(from: i, toPage: p) }
                        }
                    }
                } label: { Label("Déplacer vers…", systemImage: "arrow.right.square") }
                Button(role: .destructive) {
                    model.editConfig?.setButton(pageIndex, i, nil)
                } label: { Label("Supprimer", systemImage: "trash") }
            }
        }
    }

    /// Première case vide d'une page (ou la suivante après la dernière)
    private func firstEmpty(in p: Int) -> Int {
        guard let cfg = model.editConfig, cfg.pages.indices.contains(p) else { return 0 }
        let list = cfg.pages[p].buttons
        return list.firstIndex(where: { $0 == nil }) ?? list.count
    }

    private func duplicate(_ b: ButtonDraft) {
        model.editConfig?.setButton(pageIndex, firstEmpty(in: pageIndex), b)
    }

    private func move(from i: Int, toPage p: Int) {
        guard let b = model.editConfig?.button(pageIndex, i) else { return }
        model.editConfig?.setButton(p, firstEmpty(in: p), b)
        model.editConfig?.setButton(pageIndex, i, nil)
    }
}
