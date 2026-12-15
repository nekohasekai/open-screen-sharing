import Foundation

struct TypedComposition {
    private(set) var text = ""
    var markedRange: NSRange?
    var selection = NSRange(location: 0, length: 0)
    private(set) var typed = ""

    var length: Int {
        (text as NSString).length
    }

    func clamped(_ range: NSRange) -> NSRange {
        let location = min(max(range.location, 0), length)
        return NSRange(location: location, length: min(max(range.length, 0), length - location))
    }

    func substring(with range: NSRange) -> String {
        (text as NSString).substring(with: range)
    }

    mutating func replaceCharacters(in range: NSRange, with string: String) {
        text = (text as NSString).replacingCharacters(in: range, with: string)
    }

    mutating func takeEdit() -> (deleting: Int, inserting: String)? {
        let committed = markedRange.map { (text as NSString).replacingCharacters(in: $0, with: "") } ?? text
        guard committed != typed else { return nil }
        let kept = zip(typed, committed).prefix { $0 == $1 }.count
        let deleting = typed.count - kept
        typed = committed
        return (deleting, String(committed.dropFirst(kept)))
    }

    mutating func dropTyped() {
        typed = ""
        guard let marked = markedRange else {
            text = ""
            selection = NSRange(location: 0, length: 0)
            return
        }
        text = substring(with: marked)
        markedRange = NSRange(location: 0, length: marked.length)
        selection = clamped(NSRange(location: selection.location - marked.location, length: selection.length))
    }
}
