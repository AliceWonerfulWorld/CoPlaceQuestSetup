import Foundation
import AppKit
import CoreText
import PDFKit

struct Item: Decodable {
    let kind: String
    let title: String?
    let rows: [[String]]?
    let path: String?
}
struct Manual: Decodable {
    let name: String
    let groups: [[Item]]
    let edition: String
}
let paper = CGRect(x: 0, y: 0, width: 595.276, height: 841.89)
let margin: CGFloat = 39
let width = paper.width - 2 * margin
let bottom: CGFloat = 44
let ink = CGColor(red: 0.10, green: 0.16, blue: 0.20, alpha: 1)
let blue = CGColor(red: 0.11, green: 0.30, blue: 0.39, alpha: 1)
let border = CGColor(red: 0.78, green: 0.84, blue: 0.86, alpha: 1)
let tint = CGColor(red: 0.91, green: 0.95, blue: 0.96, alpha: 1)
let soft = CGColor(red: 0.97, green: 0.98, blue: 0.985, alpha: 1)
let pageTop = paper.height - 44
let textOptions = CTParagraphStyleCreate(nil, 0)

func rich(_ content: String, _ size: CGFloat, _ heading: Bool = false) -> NSAttributedString {
    let result = NSMutableAttributedString()
    for (i, part) in content.components(separatedBy: "**").enumerated() {
        let heavy = heading || i % 2 == 1
        let font = CTFontCreateWithName((heavy ? "HiraginoSans-W6" : "HiraginoSans-W3") as CFString, size, nil)
        result.append(NSAttributedString(string: part, attributes: [
            NSAttributedString.Key(kCTFontAttributeName as String): font,
            NSAttributedString.Key(kCTForegroundColorAttributeName as String): heading ? blue : ink,
            NSAttributedString.Key(kCTParagraphStyleAttributeName as String): textOptions
        ]))
    }
    return result
}

func height(_ label: NSAttributedString, _ width: CGFloat) -> CGFloat {
    let fs = CTFramesetterCreateWithAttributedString(label)
    let size = CTFramesetterSuggestFrameSizeWithConstraints(fs, CFRange(), nil, CGSize(width: width, height: 3000), nil)
    return ceil(size.height) + 4
}

func paint(_ label: NSAttributedString, _ x: CGFloat, _ top: CGFloat, _ w: CGFloat, _ h: CGFloat, _ ctx: CGContext?) {
    guard let ctx else { return }
    let fs = CTFramesetterCreateWithAttributedString(label)
    let frame = CTFramesetterCreateFrame(fs, CFRange(), CGPath(rect: CGRect(x:x,y:top-h,width:w,height:h),transform:nil),nil)
    ctx.textMatrix = .identity
    CTFrameDraw(frame, ctx)
}

let arguments = CommandLine.arguments.dropFirst()
let output = URL(fileURLWithPath: arguments[arguments.startIndex], isDirectory: true)
let previews = URL(fileURLWithPath: arguments[arguments.startIndex + 1], isDirectory: true)
for path in arguments.dropFirst(2) {
    let manual = try JSONDecoder().decode(Manual.self, from: Data(contentsOf:URL(fileURLWithPath:path)))
    let compact = manual.name.hasPrefix("05") || manual.name.hasPrefix("06")
    let url = output.appendingPathComponent(manual.name + ".pdf")
    var pageBox = paper
    let context = CGContext(url as CFURL, mediaBox:&pageBox,
        [kCGPDFContextTitle as String: manual.name] as CFDictionary)!
    let body: CGFloat = compact ? 9.25 : 10
    func render(_ item: Item, top: CGFloat, ctx: CGContext?) -> CGFloat {
        switch item.kind {
        case "table":
            let rows = item.rows!
            let count = rows.first!.count
            let proportions: [CGFloat]
            if count == 2 { proportions = [0.30,0.70] }
            else if count == 3 { proportions = compact ? [0.32,0.34,0.34] : [0.22,0.57,0.21] }
            else { proportions = Array(repeating:1 / CGFloat(count), count:count) }
            let columns = proportions.map { width * $0 }
            var cursor = top - 3
            for (i, row) in rows.enumerated() {
                let labels = row.map { rich($0, body - 0.35, i == 0) }
                let rowHeight = zip(labels,columns).map { height($0.0,$0.1-14) }.max()! + (compact ? 3 : 7)
                let rect = CGRect(x:margin,y:cursor-rowHeight,width:width,height:rowHeight)
                if let ctx {
                    ctx.setFillColor(i == 0 ? tint : i % 2 == 0 ? soft : CGColor(gray:1,alpha:1))
                    ctx.fill(rect)
                    ctx.setStrokeColor(border)
                    ctx.setLineWidth(0.35)
                    ctx.stroke(rect)
                }
                var x = margin
                for (label, cellWidth) in zip(labels,columns) {
                    paint(label,x+7,cursor-3,cellWidth-14,rowHeight-3,ctx)
                    x += cellWidth
                }
                cursor -= rowHeight
            }
            return top - cursor + 7
        case "image":
            let image = NSImage(contentsOfFile:item.path!)!
            var imageRect = CGRect(origin:.zero,size:image.size)
            let bitmap = image.cgImage(forProposedRect:&imageRect,context:nil,hints:nil)!
            let imageHeight = width * CGFloat(bitmap.height) / CGFloat(bitmap.width)
            if let ctx {
                ctx.draw(bitmap,in:CGRect(x:margin,y:top-imageHeight,width:width,height:imageHeight))
            }
            let label = rich(item.title!,8.5)
            let h = height(label,width)
            paint(label,margin,top-imageHeight-6,width,h,ctx)
            return imageHeight + h + 14
        default:
            let heading = item.kind != "text"
            let size: CGFloat = ["h1": compact ? 19 : 22, "h2": compact ? 11.5 : 15, "h3":16,"h4":12][item.kind] ?? body
            let label = rich(item.title!,size,heading)
            let padding: CGFloat = item.kind == "h1" ? 7 : heading ? 5 : 0
            let h = height(label,width)
            paint(label,margin,top-padding,width,h,ctx)
            return padding + h + (compact ? 1 : 3)
        }
    }
    var number = 0
    var y = pageTop
    func newPage() {
        if number > 0 { context.endPDFPage() }
        number += 1
        context.beginPDFPage(nil)
        y = pageTop
        context.setStrokeColor(blue)
        context.setLineWidth(1.1)
        context.move(to:CGPoint(x:margin,y:paper.height-32))
        context.addLine(to:CGPoint(x:paper.width-margin,y:paper.height-32))
        context.strokePath()
        paint(rich("CoPlace  /  実験運用  ·  \(manual.edition)",8),margin,29,width,16,context)
        paint(rich(String(number),8,true),paper.width-margin-24,29,24,16,context)
    }
    newPage()
    for group in manual.groups {
        let total = group.reduce(CGFloat(0)) { $0 + render($1, top:500, ctx:nil) }
        if total <= pageTop-bottom && y-total < bottom { newPage() }
        for item in group {
            let h = render(item,top:y,ctx:nil)
            precondition(h < pageTop-bottom,"block too tall for paper")
            if y-h < bottom { newPage() }
            y -= render(item,top:y,ctx:context)
        }
    }
    context.endPDFPage()
    context.closePDF()
    let pdf = PDFDocument(url:url)!
    for i in 0..<pdf.pageCount {
        let pg = pdf.page(at:i)!
        precondition(pg.string?.isEmpty == false)
        let thumb = pg.thumbnail(of:CGSize(width:560,height:792),for:.mediaBox)
        let data = NSBitmapImageRep(data:thumb.tiffRepresentation!)!.representation(using:.png,properties:[:])!
        try data.write(to:previews.appendingPathComponent(manual.name.prefix(2)+"-"+String(format:"%02d",i+1)+".png"))
    }
    print(manual.name, pdf.pageCount)
}
