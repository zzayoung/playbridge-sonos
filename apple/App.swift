import WebKit
import Foundation
#if os(macOS)
import AppKit
#else
import UIKit
import ReplayKit
#endif

class Bridge:NSObject,WKScriptMessageHandler,WKNavigationDelegate,NetServiceBrowserDelegate,NetServiceDelegate {
    var language = "en" {
        didSet {
            #if os(macOS)
            NSApp.mainMenu?.items.first?.submenu?.items.first?.title = tr("退出 PlayBridge")
            #endif
        }
    }
    lazy var strings:[String:[String]] = {
        let url = Bundle.main.resourceURL!.appendingPathComponent("controller/strings.js")
        guard let js = try? String(contentsOf:url,encoding:.utf8),let begin = js.firstIndex(of:"{"),let end = js.lastIndex(of:"}") else {return [:]}
        return (try? JSONDecoder().decode([String:[String]].self,from:Data(js[begin...end].utf8))) ?? [:]
    }()
    func tr(_ key:String)->String {
        guard let index = ["zh-TW","en","ja","ko","de","fr","es","pt-BR"].firstIndex(of:language), let values = strings[key] else {return key}
        return values[index]
    }
    let web:WKWebView
    private let search = NetServiceBrowser()
    private var services = [NetService]()
    private var addresses = Set<String>()
    #if os(macOS)
    let capture = MacCapture()
    #endif
    override init() {
        let configuration = WKWebViewConfiguration()
        web = WKWebView(frame:.zero,configuration:configuration)
        super.init()
        configuration.userContentController.add(self,name:"bridge")
        web.navigationDelegate = self
        search.delegate = self
        let dir = Bundle.main.resourceURL!.appendingPathComponent("controller")
        web.loadFileURL(dir.appendingPathComponent("index.html"),allowingReadAccessTo:dir)
    }
    func webView(_ webView:WKWebView, decidePolicyFor action:WKNavigationAction, decisionHandler:@escaping (WKNavigationActionPolicy)->Void) {
        decisionHandler(action.request.url?.isFileURL == true ? .allow : .cancel)
    }
    func netServiceBrowser(_ browser:NetServiceBrowser,didFind service:NetService,moreComing:Bool) {
        service.delegate = self;services.append(service);service.resolve(withTimeout:2)
    }
    func netServiceDidResolveAddress(_ sender:NetService) {
        for addr in sender.addresses ?? [] {
            var ip = [CChar](repeating:0,count:Int(NI_MAXHOST))
            let ok = addr.withUnsafeBytes { raw in
                getnameinfo(raw.baseAddress!.assumingMemoryBound(to:sockaddr.self),socklen_t(raw.count),&ip,socklen_t(NI_MAXHOST),nil,0,NI_NUMERICHOST)
            }
            if ok == 0 && isLocal(String(cString:ip)) {addresses.insert(String(cString:ip))}
        }
    }
    func userContentController(_ userContentController:WKUserContentController,didReceive message:WKScriptMessage) {
        guard message.frameInfo.isMainFrame,let raw = message.body as? String,
              let msg = try? JSONSerialization.jsonObject(with:Data(raw.utf8)) as? [String:Any],
              let id = msg["id"] as? Int,let op = msg["op"] as? String else {return}
        func reply(_ value:Any,_ error:String = "") {
            DispatchQueue.main.async {
                guard let data = try? JSONSerialization.data(withJSONObject:[id,value,error]) else {return}
                self.web.evaluateJavaScript("window.complete.apply(null,"+String(decoding:data,as:UTF8.self)+")")
            }
        }
        let ip = msg["ip"] as? String ?? ""
        switch op {
        case "request":
            DispatchQueue.global(qos:.userInitiated).async {
                do {
                    let room = try Room(ip)
                    reply(try room.request(msg["service"] as? String ?? "",msg["action"] as? String ?? "",msg["body"] as? String ?? ""))
                } catch {reply("",error.localizedDescription)}
            }
        case "discover":
            addresses.removeAll();services.removeAll()
            search.searchForServices(ofType:"_sonos._tcp.",inDomain:"local.")
            DispatchQueue.main.asyncAfter(deadline:.now()+2.6) {
                self.search.stop();reply(self.addresses.sorted())
            }
        case "platform":
            #if os(macOS)
            language = msg["language"] as? String ?? "en";reply("mac")
            #else
            language = msg["language"] as? String ?? "en";reply("ios")
            #endif
        case "status":
            #if os(macOS)
            let active = capture.active, busy = capture.connecting
            #else
            let active = Date().timeIntervalSince1970 - shared.double(forKey:"heartbeat") < 4, busy = false
            #endif
            let error = shared.string(forKey:"error") ?? ""
            shared.removeObject(forKey:"error")
            reply(["active":active,"busy":busy,"rate":active ? shared.string(forKey:"rate") ?? "" : "","error":error] as [String:Any])
        case "start","stop":
            #if os(macOS)
            do {try capture.toggle(msg);reply(true)} catch {reply("",error.localizedDescription)}
            #else
            if op == "start" {
                guard isLocal(ip) else {reply("","请先选择音箱");return}
                for k in ["ip","flac","resume"] {shared.set(msg[k],forKey:k)}
                shared.set(Date().timeIntervalSince1970,forKey:"armed")
            }
            let sheet = UIAlertController(title:tr(op == "start" ? "开始广播" : "停止广播"),message:tr("轻点下方系统广播按钮，确认 PlayBridge。")+"\n\n\n\n",preferredStyle:.alert)
            let picker = RPSystemBroadcastPickerView(frame:CGRect(x:105,y:76,width:60,height:60))
            picker.preferredExtension = Bundle.main.bundleIdentifier!+".broadcast"
            picker.showsMicrophoneButton = false
            picker.translatesAutoresizingMaskIntoConstraints = false
            sheet.view.addSubview(picker)
            NSLayoutConstraint.activate([picker.widthAnchor.constraint(equalToConstant:56),picker.heightAnchor.constraint(equalToConstant:56),picker.centerXAnchor.constraint(equalTo:sheet.view.centerXAnchor),picker.bottomAnchor.constraint(equalTo:sheet.view.bottomAnchor,constant:-54)])
            sheet.addAction(UIAlertAction(title:tr("关闭"),style:.cancel))
            web.window?.rootViewController?.present(sheet,animated:true)
            reply(true)
            #endif
        default:reply("","操作不可用")
        }
    }
}

#if os(macOS)
@main
class App:NSObject,NSApplicationDelegate {
    let bridge = Bridge()
    var window:NSWindow!
    static func main() {
        let app = NSApplication.shared
        let delegate = App()
        app.delegate = delegate
        app.setActivationPolicy(.regular)
        withExtendedLifetime(delegate) { app.run() }
    }
    func applicationDidFinishLaunching(_ notification:Notification) {
        window = NSWindow(contentRect:NSRect(x:0,y:0,width:1100,height:760),styleMask:[.titled,.closable,.miniaturizable,.resizable],backing:.buffered,defer:false)
        window.title = "PlayBridge";window.isReleasedWhenClosed = false
        window.contentView = bridge.web;window.center();window.makeKeyAndOrderFront(nil)
        let menu = NSMenu(),item = NSMenuItem(),appMenu = NSMenu()
        appMenu.addItem(withTitle:bridge.tr("退出 PlayBridge"),action:#selector(NSApplication.terminate(_:)),keyEquivalent:"q")
        item.submenu = appMenu;menu.addItem(item);NSApp.mainMenu = menu
        NSApp.activate(ignoringOtherApps:true)
    }
    func applicationShouldHandleReopen(_ sender:NSApplication,hasVisibleWindows flag:Bool)->Bool {
        if !flag {window.makeKeyAndOrderFront(nil)}
        return true
    }
    func applicationShouldTerminate(_ sender:NSApplication)->NSApplication.TerminateReply {
        if !bridge.capture.active {return .terminateNow}
        Task {
            while bridge.capture.connecting {try? await Task.sleep(nanoseconds:100000000)}
            await bridge.capture.stop()
            await MainActor.run {sender.reply(toApplicationShouldTerminate:true)}
        }
        return .terminateLater
    }
}
#else
@main
class App:UIResponder,UIApplicationDelegate {
    var window:UIWindow?
    var bridge:Bridge!
    func application(_ application:UIApplication,didFinishLaunchingWithOptions opts:[UIApplication.LaunchOptionsKey:Any]? = nil)->Bool {
        let w = UIWindow(frame:UIScreen.main.bounds), vc = UIViewController()
        bridge = Bridge();vc.view = bridge.web;bridge.web.scrollView.contentInsetAdjustmentBehavior = .never
        w.rootViewController = vc;window = w;w.makeKeyAndVisible()
        return true
    }
}
#endif
