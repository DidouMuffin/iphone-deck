import SwiftUI
import UIKit

/// Lecture en cours sur le PC (via Islet s'il est ouvert, sinon les contrôles média de Windows)
struct MusicView: View {
    @EnvironmentObject var model: DeckModel
    @State var scrubbing = false
    @State var scrub: Double = 0
    @State var volume: Double = 50
    @State var editingVolume = false
    @State var lastVolumeSent = Date.distantPast

    var body: some View {
        ZStack {
            // fond : la pochette floutée
            if let cover = model.cover {
                Image(uiImage: cover)
                    .resizable()
                    .scaledToFill()
                    .blur(radius: 50)
                    .opacity(0.55)
                    .clipped()
                    .ignoresSafeArea()
                    .transition(.opacity)
            }

            if model.media.has {
                content
            } else {
                VStack(spacing: 12) {
                    Image(systemName: "music.note.list").font(.system(size: 44, weight: .light))
                    Text("Aucune musique en cours sur le PC").font(.title3.weight(.medium))
                    Text("Lancez Spotify, YouTube ou un autre lecteur : il apparaîtra ici.")
                        .font(.footnote).opacity(0.7)
                }
                .foregroundStyle(.white.opacity(0.8))
            }
        }
        .animation(.easeInOut(duration: 0.4), value: model.media.coverId)
        .onAppear { volume = model.media.volume ?? volume }
        .onChange(of: model.media.volume) { v in
            if !editingVolume, let v = v { volume = v }
        }
    }

    private var content: some View {
        GeometryReader { geo in
            let side = min(geo.size.height - 24, geo.size.width * 0.42)
            HStack(spacing: 24) {
                coverView(side: side)
                VStack(alignment: .leading, spacing: 14) {
                    VStack(alignment: .leading, spacing: 4) {
                        Text(model.media.title.isEmpty ? "Titre inconnu" : model.media.title)
                            .font(.system(size: 24, weight: .bold))
                            .lineLimit(2)
                            .minimumScaleFactor(0.7)
                        Text(model.media.artist)
                            .font(.system(size: 17, weight: .medium))
                            .opacity(0.75)
                            .lineLimit(1)
                        Text(sourceLine)
                            .font(.system(size: 12, weight: .medium))
                            .opacity(0.5)
                            .lineLimit(1)
                    }
                    progress
                    controls
                    volumeRow
                }
                .foregroundStyle(.white)
                .frame(maxWidth: .infinity, alignment: .leading)
            }
            .padding(.horizontal, 20)
            .frame(width: geo.size.width, height: geo.size.height)
        }
    }

    private var sourceLine: String {
        var parts: [String] = []
        if !model.media.album.isEmpty { parts.append(model.media.album) }
        if !model.media.app.isEmpty { parts.append(model.media.app) }
        parts.append(model.media.source == "islet" ? "via Islet" : "via Windows")
        return parts.joined(separator: " · ")
    }

    private func coverView(side: CGFloat) -> some View {
        ZStack {
            if let cover = model.cover {
                Image(uiImage: cover)
                    .resizable()
                    .scaledToFill()
            } else {
                LinearGradient(colors: [.pink, .purple], startPoint: .topLeading, endPoint: .bottomTrailing)
                Image(systemName: "music.note").font(.system(size: side * 0.35, weight: .light)).foregroundStyle(.white)
            }
        }
        .frame(width: max(side, 40), height: max(side, 40))
        .clipShape(RoundedRectangle(cornerRadius: 22, style: .continuous))
        .shadow(color: .black.opacity(0.5), radius: 18, y: 8)
        .scaleEffect(model.media.playing ? 1 : 0.92)
        .animation(.spring(response: 0.45, dampingFraction: 0.7), value: model.media.playing)
    }

    private var progress: some View {
        TimelineView(.periodic(from: .now, by: 0.5)) { ctx in
            let dur = max(model.media.dur, 0)
            let pos = scrubbing ? scrub : model.media.position(at: ctx.date)
            VStack(spacing: 2) {
                if dur > 0 {
                    Slider(value: Binding(get: { pos }, set: { scrub = $0 }), in: 0...dur,
                           onEditingChanged: { editing in
                               if editing {
                                   scrub = pos
                                   scrubbing = true
                               } else {
                                   model.mediaCommand("seek", value: scrub)
                                   scrubbing = false
                               }
                           })
                        .tint(.white)
                    HStack {
                        Text(formatTime(pos))
                        Spacer()
                        Text("-" + formatTime(dur - pos))
                    }
                    .font(.system(size: 11, weight: .medium).monospacedDigit())
                    .opacity(0.6)
                }
            }
        }
    }

    private var controls: some View {
        HStack(spacing: 18) {
            GlassCircleButton(icon: "backward.fill", tint: .white, size: 50) { model.mediaCommand("previous") }
            GlassCircleButton(icon: model.media.playing ? "pause.fill" : "play.fill", tint: .pink, size: 64,
                              iconScale: 0.42, active: true) { model.mediaCommand("playpause") }
            GlassCircleButton(icon: "forward.fill", tint: .white, size: 50) { model.mediaCommand("next") }
        }
    }

    private var volumeRow: some View {
        HStack(spacing: 10) {
            Button { model.mediaCommand("mute", muted: !model.media.muted) } label: {
                Image(systemName: model.media.muted ? "speaker.slash.fill" : volumeIcon)
                    .font(.system(size: 15, weight: .semibold))
                    .frame(width: 30)
            }
            .buttonStyle(PressStyle())
            Slider(value: $volume, in: 0...100, onEditingChanged: { editing in
                editingVolume = editing
                if !editing { model.mediaCommand("volume", value: volume.rounded()) }
            })
            .tint(.white)
            .onChange(of: volume) { v in
                // pendant le glissement : quelques envois par seconde, pas plus
                guard editingVolume, Date().timeIntervalSince(lastVolumeSent) > 0.15 else { return }
                lastVolumeSent = Date()
                model.mediaCommand("volume", value: v.rounded())
            }
            Text("\(Int(volume))")
                .font(.system(size: 12, weight: .semibold).monospacedDigit())
                .frame(width: 30)
                .opacity(0.7)
        }
        .opacity(model.media.volume == nil ? 0.4 : 1)
        .disabled(model.media.volume == nil)
    }

    private var volumeIcon: String {
        volume < 1 ? "speaker.fill" : volume < 50 ? "speaker.wave.1.fill" : "speaker.wave.3.fill"
    }
}
