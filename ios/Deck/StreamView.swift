import SwiftUI

/// Pilotage d'OBS (obs-websocket v5, via l'agent du PC)
struct StreamView: View {
    @EnvironmentObject var model: DeckModel
    @State var password = ""

    var body: some View {
        Group {
            if model.obs.connected {
                connected
            } else {
                notConnected
            }
        }
        .foregroundStyle(.white)
    }

    // MARK: OBS absent ou pas connecté

    private var notConnected: some View {
        VStack(spacing: 14) {
            Image(systemName: model.obs.running ? "exclamationmark.triangle" : "video.slash")
                .font(.system(size: 40, weight: .light))
            Text(model.obs.running ? "OBS est ouvert mais pas connecté" : "OBS n'est pas lancé")
                .font(.title3.weight(.semibold))
            if let err = model.obs.error, model.obs.running {
                Text(err).font(.footnote).opacity(0.75).multilineTextAlignment(.center).frame(maxWidth: 420)
            }
            if model.obs.running {
                Text("Dans OBS : Outils › Paramètres du serveur WebSocket › « Activer ». Si un mot de passe est demandé, tapez-le ici (il est gardé chiffré sur le PC).")
                    .font(.caption).opacity(0.6).multilineTextAlignment(.center).frame(maxWidth: 460)
                HStack(spacing: 8) {
                    SecureField("Mot de passe OBS", text: $password)
                        .textContentType(.password)
                        .padding(.horizontal, 12).padding(.vertical, 9)
                        .glass(Color(white: 0.3), radius: 14, enabled: model.glassOn, strength: 0.3)
                        .frame(width: 240)
                    Button("Envoyer") {
                        model.sendObsPassword(password)
                        password = ""
                    }
                    .buttonStyle(PressStyle())
                    .padding(.horizontal, 14).padding(.vertical, 9)
                    .glass(.blue, radius: 14, enabled: model.glassOn, interactive: true, strength: 0.7)
                    .disabled(password.isEmpty)
                }
            } else {
                Text("Ouvrez OBS sur le PC : cet écran se remplira tout seul.")
                    .font(.footnote).opacity(0.7)
            }
        }
        .padding()
    }

    // MARK: OBS connecté

    private var connected: some View {
        HStack(alignment: .top, spacing: 12) {
            ScrollView(.vertical, showsIndicators: false) {
                VStack(alignment: .leading, spacing: 14) {
                    mainButtons
                    if !model.obs.scenes.isEmpty {
                        section("Scènes")
                        ScrollView(.horizontal, showsIndicators: false) {
                            HStack(spacing: 8) {
                                ForEach(model.obs.scenes, id: \.self) { scene in
                                    GlassChip(title: scene, icon: scene == model.obs.scene ? "dot.radiowaves.left.and.right" : nil,
                                              tint: .red, selected: scene == model.obs.scene) {
                                        model.obsCommand("scene", extra: ["name": scene])
                                        model.obs.scene = scene
                                    }
                                }
                            }
                            .padding(.vertical, 2)
                        }
                    }
                    if !model.obs.sources.isEmpty {
                        section("Sources de « \(model.obs.scene) »")
                        ScrollView(.horizontal, showsIndicators: false) {
                            HStack(spacing: 8) {
                                ForEach(model.obs.sources) { src in
                                    GlassChip(title: src.name, icon: src.on ? "eye.fill" : "eye.slash",
                                              tint: .teal, selected: src.on) {
                                        model.obsCommand("source", extra: ["id": src.id, "on": !src.on])
                                        if let i = model.obs.sources.firstIndex(where: { $0.id == src.id }) {
                                            model.obs.sources[i].on.toggle()
                                        }
                                    }
                                }
                            }
                            .padding(.vertical, 2)
                        }
                    }
                }
                .padding(.vertical, 10)
                .padding(.leading, 12)
            }
            mixer
                .frame(width: 250)
                .padding(.vertical, 10)
        }
    }

    private func section(_ title: String) -> some View {
        Text(title.uppercased())
            .font(.system(size: 11, weight: .bold))
            .opacity(0.55)
    }

    private var mainButtons: some View {
        TimelineView(.periodic(from: .now, by: 1)) { ctx in
            let elapsed = ctx.date.timeIntervalSince(model.obs.receivedAt) * 1000
            let liveMs = model.obs.liveMs + (model.obs.live ? elapsed : 0)
            let recMs = model.obs.recMs + (model.obs.rec && !model.obs.recPaused ? elapsed : 0)
            HStack(spacing: 10) {
                bigButton(title: model.obs.live ? "En direct" : "Diffuser",
                          detail: model.obs.live ? formatTime(liveMs / 1000) : "Démarrer",
                          icon: "dot.radiowaves.left.and.right", tint: .red, active: model.obs.live) {
                    model.obsCommand("toggleStream")
                }
                bigButton(title: model.obs.rec ? (model.obs.recPaused ? "En pause" : "Enregistre") : "Enregistrer",
                          detail: model.obs.rec ? formatTime(recMs / 1000) : "Démarrer",
                          icon: "record.circle", tint: .orange, active: model.obs.rec) {
                    model.obsCommand("toggleRecord")
                }
                VStack(spacing: 8) {
                    smallButton("Pause", icon: model.obs.recPaused ? "play.fill" : "pause.fill", enabled: model.obs.rec) {
                        model.obsCommand("pauseRecord")
                    }
                    smallButton("Marqueur", icon: "bookmark.fill", enabled: model.obs.rec) {
                        model.obsCommand("marker")
                    }
                }
                VStack(spacing: 8) {
                    smallButton("Replay", icon: "gobackward", enabled: true) { model.obsCommand("replay") }
                    smallButton("Caméra virt.", icon: "web.camera", enabled: true) { model.obsCommand("virtualcam") }
                }
            }
        }
    }

    private func bigButton(title: String, detail: String, icon: String, tint: Color, active: Bool,
                           action: @escaping () -> Void) -> some View {
        Button(action: action) {
            VStack(alignment: .leading, spacing: 6) {
                Image(systemName: icon)
                    .font(.system(size: 22, weight: .semibold))
                    .symbolRenderingMode(.hierarchical)
                Spacer(minLength: 0)
                Text(title).font(.system(size: 15, weight: .bold))
                Text(detail).font(.system(size: 13, weight: .medium).monospacedDigit()).opacity(0.8)
            }
            .padding(12)
            .frame(width: 130, height: 104, alignment: .leading)
            .contentShape(Rectangle())
        }
        .buttonStyle(PressStyle())
        .glass(active ? tint : Color(white: 0.3), radius: 22, enabled: model.glassOn, interactive: true,
               strength: active ? 0.85 : 0.3)
        .overlay(
            RoundedRectangle(cornerRadius: 22, style: .continuous)
                .strokeBorder(tint.opacity(active ? 0.9 : 0), lineWidth: 2)
        )
        .animation(.spring(response: 0.3, dampingFraction: 0.75), value: active)
    }

    private func smallButton(_ title: String, icon: String, enabled: Bool, action: @escaping () -> Void) -> some View {
        Button(action: action) {
            HStack(spacing: 6) {
                Image(systemName: icon).font(.system(size: 13, weight: .semibold))
                Text(title).font(.system(size: 12, weight: .semibold)).lineLimit(1).minimumScaleFactor(0.8)
            }
            .frame(width: 112, height: 48)
            .contentShape(Rectangle())
        }
        .buttonStyle(PressStyle())
        .glass(Color(white: 0.35), radius: 16, enabled: model.glassOn, interactive: true, strength: 0.35)
        .opacity(enabled ? 1 : 0.4)
        .disabled(!enabled)
    }

    // MARK: Mélangeur audio

    private var mixer: some View {
        VStack(alignment: .leading, spacing: 8) {
            section("Mélangeur audio")
            if model.obs.audio.isEmpty {
                Text("Aucune source audio").font(.footnote).opacity(0.6)
            }
            ScrollView(.vertical, showsIndicators: false) {
                VStack(spacing: 8) {
                    ForEach(model.obs.audio) { input in
                        AudioRow(input: input)
                    }
                }
            }
        }
        .padding(12)
        .glass(Color(white: 0.12), radius: 22, enabled: model.glassOn, strength: 0.3)
        .padding(.trailing, 6)
    }
}

/// Une ligne du mélangeur : couper + volume
struct AudioRow: View {
    @EnvironmentObject var model: DeckModel
    let input: ObsAudio
    @State var value: Double = 0
    @State var editing = false
    @State var lastSent = Date.distantPast

    var body: some View {
        VStack(alignment: .leading, spacing: 4) {
            HStack(spacing: 6) {
                Image(systemName: icon).font(.system(size: 12, weight: .semibold)).opacity(0.8)
                Text(input.name).font(.system(size: 13, weight: .semibold)).lineLimit(1)
                Spacer()
                Button {
                    model.obsCommand("mute", extra: ["input": input.name, "muted": !input.muted])
                    if let i = model.obs.audio.firstIndex(where: { $0.name == input.name }) {
                        model.obs.audio[i].muted.toggle()
                    }
                } label: {
                    Image(systemName: input.muted ? "mic.slash.fill" : "speaker.wave.2.fill")
                        .font(.system(size: 13, weight: .bold))
                        .foregroundStyle(input.muted ? Color.red : Color.white)
                        .frame(width: 34, height: 28)
                        .contentShape(Rectangle())
                }
                .buttonStyle(PressStyle())
                .glass(input.muted ? .red : Color(white: 0.35), radius: 10, enabled: model.glassOn, interactive: true,
                       strength: input.muted ? 0.5 : 0.3)
            }
            Slider(value: $value, in: 0...1, onEditingChanged: { e in
                editing = e
                if !e { send() }
            })
            .tint(input.muted ? Color.gray : Color.green)
            .onChange(of: value) { _ in
                guard editing, Date().timeIntervalSince(lastSent) > 0.12 else { return }
                send()
            }
        }
        .padding(8)
        .background(RoundedRectangle(cornerRadius: 14, style: .continuous).fill(Color.white.opacity(0.06)))
        .onAppear { value = input.vol }
        .onChange(of: input.vol) { v in if !editing { value = v } }
    }

    private var icon: String {
        switch input.kind {
        case "mic": return "mic.fill"
        case "desktop": return "desktopcomputer"
        default: return "waveform"
        }
    }

    private func send() {
        lastSent = Date()
        model.obsCommand("volume", extra: ["input": input.name, "value": (value * 1000).rounded() / 1000], feedback: false)
    }
}
