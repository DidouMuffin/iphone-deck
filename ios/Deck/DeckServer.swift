import Foundation
import Network

/// Serveur TCP local (port 2345). Le PC s'y connecte à travers le câble USB via usbmuxd.
/// Trames : 4 octets de longueur (big-endian) + JSON UTF-8.
final class DeckServer {
    static let port: UInt16 = 2345
    private let queue = DispatchQueue(label: "deck.server")
    private var listener: NWListener?
    private var connection: NWConnection?

    var onMessage: (([String: Any], Data) -> Void)?
    var onConnectionChanged: ((Bool) -> Void)?

    func start() {
        queue.async { self.startListener() }
    }

    func stop() {
        queue.async {
            self.listener?.cancel()
            self.listener = nil
            self.connection?.cancel()
            self.connection = nil
        }
    }

    private func startListener() {
        guard listener == nil else { return }
        do {
            let params = NWParameters.tcp
            params.allowLocalEndpointReuse = true
            params.requiredInterfaceType = .loopback   // uniquement le tunnel USB, jamais le Wi-Fi
            let l = try NWListener(using: params, on: NWEndpoint.Port(rawValue: Self.port)!)
            l.newConnectionHandler = { [weak self] conn in self?.accept(conn) }
            l.stateUpdateHandler = { [weak self] state in
                if case .failed = state {
                    // Port occupé ou erreur réseau : on réessaie un peu plus tard
                    self?.listener?.cancel()
                    self?.listener = nil
                    self?.queue.asyncAfter(deadline: .now() + 2) { self?.startListener() }
                }
            }
            listener = l
            l.start(queue: queue)
        } catch {
            queue.asyncAfter(deadline: .now() + 2) { [weak self] in self?.startListener() }
        }
    }

    private func accept(_ conn: NWConnection) {
        // Une seule connexion : la nouvelle remplace l'ancienne
        connection?.cancel()
        connection = conn
        conn.stateUpdateHandler = { [weak self, weak conn] state in
            guard let self, let conn, conn === self.connection else { return }
            switch state {
            case .ready:
                self.onConnectionChanged?(true)
                self.receiveHeader(on: conn)
            case .failed, .cancelled:
                self.connection = nil
                self.onConnectionChanged?(false)
            default:
                break
            }
        }
        conn.start(queue: queue)
    }

    private func receiveHeader(on conn: NWConnection) {
        conn.receive(minimumIncompleteLength: 4, maximumLength: 4) { [weak self] data, _, isComplete, error in
            guard let self else { return }
            guard error == nil, let data, data.count == 4 else {
                if isComplete || error != nil { conn.cancel() }
                return
            }
            let length = data.reduce(0) { ($0 << 8) | Int($1) }
            // 8 Mio : la config peut contenir des images (fond d'écran, icônes)
            guard length >= 0, length <= 8 << 20 else { conn.cancel(); return }
            if length == 0 { self.receiveHeader(on: conn); return }
            self.receiveBody(on: conn, length: length)
        }
    }

    private func receiveBody(on conn: NWConnection, length: Int) {
        conn.receive(minimumIncompleteLength: length, maximumLength: length) { [weak self] data, _, _, error in
            guard let self else { return }
            guard error == nil, let data, data.count == length else { conn.cancel(); return }
            if let obj = try? JSONSerialization.jsonObject(with: data) as? [String: Any] {
                self.onMessage?(obj, data)
            }
            self.receiveHeader(on: conn)
        }
    }

    func send(_ message: [String: Any]) {
        queue.async {
            guard let conn = self.connection,
                  let body = try? JSONSerialization.data(withJSONObject: message) else { return }
            let n = UInt32(body.count).bigEndian
            var frame = withUnsafeBytes(of: n) { Data($0) }
            frame.append(body)
            conn.send(content: frame, completion: .contentProcessed { _ in })
        }
    }
}
