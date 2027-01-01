import Foundation
import Network

struct Fault: LocalizedError {
    let message: String
    init(_ message: String) { self.message = message }
    var errorDescription: String? { message }
}

#if os(iOS)
let shared = UserDefaults(suiteName: "group.io.github.zzayoung.playbridge")!
#else
let shared = UserDefaults.standard
#endif
func isLocal(_ ip: String) -> Bool {
    guard let addr = IPv4Address(ip) else { return false }
    let b = Array(addr.rawValue)
    return b[0] == 10 || (b[0] == 172 && (16...31).contains(b[1])) || (b[0] == 192 && b[1] == 168)
}

// Requests run off the UI and audio queues.
struct Room {
    let ip: String
    init(_ ip: String) throws {
        guard isLocal(ip) else { throw Fault("请填写局域网 IPv4 地址") }
        self.ip = ip
    }
    func request(_ service: String, _ action: String, _ body: String) throws -> String {
        let path: String
        switch service {
        case "": path = "/xml/device_description.xml"
        case "ContentDirectory": path = "/MediaServer/ContentDirectory/Control"
        case "RenderingControl","AVTransport": path = "/MediaRenderer/\(service)/Control"
        case "ZoneGroupTopology": path = "/ZoneGroupTopology/Control"
        default: throw Fault("不支持的服务")
        }
        var req = URLRequest(url: URL(string:"http://\(ip):1400\(path)")!, cachePolicy:.reloadIgnoringLocalCacheData, timeoutInterval:5)
        if !service.isEmpty {
            let key = "urn:schemas-upnp-org:service:\(service):1"
            req.httpMethod = "POST"
            req.setValue("text/xml; charset=utf-8",forHTTPHeaderField:"Content-Type")
            req.setValue("\"\(key)#\(action)\"",forHTTPHeaderField:"SOAPACTION")
            req.httpBody = Data("""
            <s:Envelope xmlns:s="http://schemas.xmlsoap.org/soap/envelope/" s:encodingStyle="http://schemas.xmlsoap.org/soap/encoding/"><s:Body><u:\(action) xmlns:u="\(key)">\(body)</u:\(action)></s:Body></s:Envelope>
            """.utf8)
        }
        let data = try NSURLConnection.sendSynchronousRequest(req, returning: nil)
        return String(decoding:data,as:UTF8.self)
    }
    @discardableResult
    func av(_ action:String, _ args: [(String,String)] = []) throws -> [String:String] {
        var body = "<InstanceID>0</InstanceID>"
        for (k,v) in args {
            let s = v.replacingOccurrences(of:"&",with:"&amp;").replacingOccurrences(of:"<",with:"&lt;").replacingOccurrences(of:">",with:"&gt;")
            body += "<\(k)>\(s)</\(k)>"
        }
        let doc = try request("AVTransport",action,body)
        let receiver = Fields(), parser = XMLParser(data:Data(doc.utf8))
        parser.delegate = receiver
        guard parser.parse(), receiver.result["errorCode"] == nil else { throw Fault("Sonos \(action) 失败") }
        return receiver.result
    }
    func set(_ uri:String,_ meta:String = "") throws {
        try av("SetAVTransportURI",[("CurrentURI",uri),("CurrentURIMetaData",meta)])
    }
    func localIP() throws -> String {
        let fd = socket(AF_INET,SOCK_DGRAM,0)
        guard fd >= 0 else { throw Fault("无法创建网络连接") }
        defer { close(fd) }
        var dst = sockaddr_in()
        dst.sin_len = UInt8(MemoryLayout<sockaddr_in>.size)
        dst.sin_family = sa_family_t(AF_INET)
        dst.sin_port = UInt16(1400).bigEndian
        dst.sin_addr.s_addr = inet_addr(ip)
        var len = socklen_t(MemoryLayout<sockaddr_in>.size)
        let status = withUnsafeMutablePointer(to:&dst) { p in
            p.withMemoryRebound(to:sockaddr.self,capacity:1) { sa -> Int32 in
                guard connect(fd,sa,len) == 0 else { return -1 }
                return getsockname(fd,sa,&len)
            }
        }
        guard status == 0 else { throw Fault("无法连接音箱，请检查本地网络权限") }
        return String(cString:inet_ntoa(dst.sin_addr))
    }
}
private class Fields: NSObject, XMLParserDelegate {
    var result = [String:String]()
    private var text = ""
    func parser(_ parser: XMLParser, didStartElement elementName:String, namespaceURI:String?, qualifiedName:String?, attributes:[String:String]) { text = "" }
    func parser(_ parser:XMLParser, foundCharacters string:String){ text += string }
    func parser(_ parser:XMLParser, didEndElement elementName:String, namespaceURI:String?, qualifiedName:String?) { result[elementName] = text }
}

