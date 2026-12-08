import Foundation

struct DeckLayout: Codable, Equatable {
    var cols: Int
    var rows: Int
    var page: Int
    var brightness: Double?
    var pages: [DeckPage]

    static let empty = DeckLayout(cols: 5, rows: 3, page: 0, brightness: nil, pages: [])
}

struct DeckPage: Codable, Equatable {
    var name: String
    var buttons: [DeckButton?]
}

struct DeckButton: Codable, Equatable, Identifiable {
    var id: String
    var label: String?
    var icon: String?
    var color: String?
    var background: String?
    var on: Bool?
}
