import Foundation
import AVFoundation

// Check the actual wire header and consecutive frames, including frame numbers over 127.
let block = (0..<960).map { Float(($0*103 % 4096)-2048)/32768 }
for flac in [true,false] {
    let wire = Wire(flac:flac)
    let url = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString+(flac ? ".flac" : ".wav"))
    defer {try? FileManager.default.removeItem(at:url)}
    var data = wire.header
    for n in 0..<160 {data.append(wire.frame(block,number:n))}
    if !flac {
        // A finite file requires real lengths in place of the streaming placeholders.
        var size = UInt32(data.count-8).littleEndian
        data.replaceSubrange(4..<8,with:withUnsafeBytes(of:&size){Data($0)})
        size = UInt32(data.count-44).littleEndian
        data.replaceSubrange(40..<44,with:withUnsafeBytes(of:&size){Data($0)})
    }
    try data.write(to:url)
    let f = try AVAudioFile(forReading:url)
    let buf = AVAudioPCMBuffer(pcmFormat:f.processingFormat,frameCapacity:480*150)!
    try f.read(into:buf)
    precondition(f.fileFormat.sampleRate == 48000 && f.fileFormat.channelCount == 2)
    precondition(buf.frameLength == 480*150)
    for i in 0..<Int(buf.frameLength) {
        for ch in 0...1 {precondition(buf.floatChannelData![ch][i] == block[2*(i%480)+ch])}
    }
    print("PASS",url.pathExtension,"48000 Hz stereo round trip")
}
