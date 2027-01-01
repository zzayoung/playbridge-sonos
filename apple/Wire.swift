import Foundation

// 10 ms frames of stereo 48 kHz audio. Verbatim FLAC uses the same format as Windows.
struct Wire {
    let flac: Bool
    static let crc: [UInt16] = (0..<256).map { i in
        var n = UInt16(i << 8)
        for _ in 0..<8 { n = (n << 1) ^ (n & 0x8000 == 0 ? 0 : 0x8005) }
        return n
    }
    var header: Data {
        if !flac {
            return Data([82,73,70,70,36,240,255,127,87,65,86,69,102,109,116,32,16,0,0,0,
                         1,0,2,0,128,187,0,0,0,238,2,0,4,0,16,0,100,97,116,97,0,240,255,127])
        }
        var b = [UInt8](repeating:0,count:42)
        b.replaceSubrange(0..<12,with:[102,76,97,67,128,0,0,34,1,224,1,224])
        b[18] = 0x0b; b[19] = 0xb8; b[20] = 0x03; b[21] = 0x70
        return Data(b)
    }
    func frame(_ samples:[Float], number:Int) -> Data {
        var b = [UInt8]()
        b.reserveCapacity(2900)
        if !flac {
            for f in samples {
                let n = Int16(clamping:Int((f*32768).rounded()))
                b.append(UInt8(truncatingIfNeeded:n)); b.append(UInt8(truncatingIfNeeded:n >> 8))
            }
            return Data(b)
        }
        b += [255,248,0x7a,0x1c]
        if number < 128 { b.append(UInt8(number)) }
        else {
            let width = number < 2048 ? 2 : number < 65536 ? 3 : number < 2097152 ? 4 : number < 67108864 ? 5 : 6
            let head = (255 << (8-width)) | (number >> (6*(width-1)))
            b.append(UInt8(truncatingIfNeeded:head))
            for i in (0..<(width-1)).reversed() { b.append(UInt8(128 | ((number >> (6*i)) & 63))) }
        }
        b += [1,223]
        var crc8:UInt8 = 0
        for byte in b {
            crc8 ^= byte
            for _ in 0..<8 { crc8 = (crc8 << 1) ^ (crc8 & 128 == 0 ? 0 : 7) }
        }
        b.append(crc8)
        for c in 0...1 {
            b.append(2)
            for i in stride(from:c,to:960,by:2) {
                let n = min(8388607,max(-8388608,Int((samples[i]*8388608).rounded())))
                b.append(UInt8(truncatingIfNeeded:n >> 16))
                b.append(UInt8(truncatingIfNeeded:n >> 8))
                b.append(UInt8(truncatingIfNeeded:n))
            }
        }
        var check:UInt16 = 0
        for v in b { check = (check << 8) ^ Self.crc[Int(check >> 8) ^ Int(v)] }
        b.append(UInt8(check >> 8)); b.append(UInt8(truncatingIfNeeded:check))
        return Data(b)
    }
}

