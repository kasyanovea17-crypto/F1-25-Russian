using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Web.Script.Serialization;

// No product or PowerShell host is started. Native errors and result data are fixtures.
internal static class ProtectionFlowTests {
    static int checks;
    const string PrivatePath = @"C:\Users\TestPrivateAccount\Downloads\Launcher.exe";
    static void Check(bool ok, string message) {
        checks++;
        if (!ok) throw new InvalidDataException(message);
    }
    static string Read(ZipArchive report, string entry) {
        using (var input = new StreamReader(report.GetEntry(entry).Open(), Encoding.UTF8))
            return input.ReadToEnd();
    }

    static int Main(string[] args) {
        try {
            if (args.Length != 1) throw new ArgumentException("Specify fresh test directory.");
            string root = Path.GetFullPath(args[0]);
            if (File.Exists(root) || Directory.Exists(root)) throw new IOException("Test target exists.");
            string store = Path.Combine(root,"journal");
            string home = Path.Combine(root,"package"), game = Path.Combine(root,"missing-game");
            Directory.CreateDirectory(home);
            SupportDiagnostics.InitializeForTests(home,store);

            foreach (int native in new [] {225,226,577,1260}) {
                var win = new Win32Exception(native,PrivatePath);
                var io = new IOException(PrivatePath,unchecked((int)0x80070000) | native);
                string tag = native < 500 ? "WINDOWS_PROTECTION" : native == 577 ? "WINDOWS_SIGNATURE" : "WINDOWS_POLICY";
                foreach (Exception cause in new Exception[] {win,io}) {
                    var outer = new InvalidOperationException("fixture",cause);
                    string ui = StartupDiagnostics.Message(outer);
                    Check(ui.StartsWith("["+tag+"]",StringComparison.Ordinal) && ui.Contains(native.ToString()), "startup: "+native);
                    Check(!ui.Contains("TestPrivateAccount"), "no path in guidance");
                    string host = SupportDiagnostics.HostError(outer);
                    Check(host.StartsWith("["+tag+"]",StringComparison.Ordinal) && host.Contains(native.ToString()), "host: "+native);
                    Check(!host.Contains("TestPrivateAccount"), "no path in host guidance");
                    Check(SupportDiagnostics.SecurityStep(ui).Length>0, "missing help: "+native);
                }
            }
            var lowWord = new IOException("not Win32",unchecked((int)0x812300E1));
            Check(StartupDiagnostics.Kind(lowWord)=="other","low word collision");
            Check(!SupportDiagnostics.HostError(lowWord).Contains("WINDOWS_PROTECTION"),"non-Win32 code");
            Check(SupportDiagnostics.ScriptSecurity(1,"unrelated exit")=="","no inference from code 1");
            Check(SupportDiagnostics.ScriptSecurity(0,"PSSecurityException")=="","no inference on success");
            Check(SupportDiagnostics.ScriptSecurity(1,null)=="","no stderr");
            Check(SupportDiagnostics.ScriptSecurity(1,"XXXNotPSSecurityException")=="","false substring");
            foreach (string marker in new [] {"PSSecurityException", "ScriptContainedMaliciousContent"}) {
                string reason = SupportDiagnostics.ScriptSecurity(1,PrivatePath+"\n"+marker+",PowerShell");
                Check(reason.StartsWith("[SCRIPT_SECURITY]",StringComparison.Ordinal), "missing script hint");
                Check(!reason.Contains("TestPrivateAccount"),"no raw stderr");
                Check(!reason.Contains("WINDOWS_PROTECTION"),"no invented virus");
            }
            string unknown = SupportDiagnostics.MissingResult(1);
            Check(unknown.StartsWith("[SCRIPT_NO_RESULT]",StringComparison.Ordinal) && unknown.Contains("неизвестна"),"unknown outcome");
            Check(SupportDiagnostics.SecurityStep("[PACKAGE_MISSING] Launcher.exe").Contains("карантина"),"quarantine guidance");
            Check(SupportDiagnostics.SecurityStep("[PACKAGE_INTEGRITY]").Length>0,"invalid package");
            Check(SupportDiagnostics.SecurityStep("Обычный отказ в доступе")=="","access is not detection");
            const string trace = "DynamicClass.lambda_method System.Management.Automation.MutableTuple";
            var scenarios = new [] {
                new { code=-65536, reason=trace, error=(Exception)null, category="POWERSHELL_INIT" },
                new { code=-65536, reason="DynamicClass.lambda_method", error=(Exception)null, category="OTHER" },
                new { code=-65536, reason=trace, error=(Exception)new Win32Exception(225,PrivatePath), category="WINDOWS_PROTECTION" },
                new { code=1, reason=trace, error=(Exception)null, category="OTHER" },
                new { code=1, reason="", error=(Exception)new Win32Exception(5,"fixture"), category="ACCESS_DENIED" },
                new { code=-1, reason="", error=(Exception)new Win32Exception(1223,"fixture"), category="CANCELLED" },
                new { code=-1, reason="", error=(Exception)new Win32Exception(1260,"fixture"), category="WINDOWS_POLICY" },
                new { code=-1, reason="", error=(Exception)new Win32Exception(577,"fixture"), category="WINDOWS_SIGNATURE" },
                new { code=225, reason="", error=(Exception)null, category="OTHER" },
                new { code=1, reason="[WINDOWS_PROTECTION] not native evidence", error=(Exception)null, category="OTHER" },
                new { code=1, reason=SupportDiagnostics.HostError(new Win32Exception(226,PrivatePath)), error=(Exception)null, category="WINDOWS_PROTECTION" },
                new { code=1, reason=SupportDiagnostics.HostError(new Win32Exception(1260,PrivatePath)), error=(Exception)null, category="WINDOWS_POLICY" },
                new { code=1, reason=SupportDiagnostics.HostError(new Win32Exception(577,PrivatePath)), error=(Exception)null, category="WINDOWS_SIGNATURE" },
                new { code=1, reason="[WINDOWS_SIGNATURE] Не подтверждена подпись EA: fixture", error=(Exception)null, category="WINDOWS_SIGNATURE" },
                new { code=1, reason=unknown, error=(Exception)null, category="SCRIPT_NO_RESULT" },
                new { code=-1, reason="", error=(Exception)new IOException("[PACKAGE_MISSING] Launcher.exe"), category="PACKAGE_MISSING" },
                new { code=-1, reason="", error=(Exception)new IOException("[PACKAGE_INTEGRITY] Launcher.exe"), category="PACKAGE_INTEGRITY" },
                new { code=1, reason=SupportDiagnostics.ScriptSecurity(1,"PSSecurityException"), error=(Exception)null, category="SCRIPT_SECURITY" },
                new { code=-1, reason="", error=(Exception)new IOException("wrapped",new IOException(PrivatePath,unchecked((int)0x800700E2))), category="WINDOWS_PROTECTION" },
                new { code=-1, reason="", error=(Exception)new Win32Exception(225,PrivatePath), category="WINDOWS_PROTECTION" }
            };
            foreach (var item in scenarios) {
                string operation=SupportDiagnostics.Begin("text","prepare",game);
                SupportDiagnostics.Stage(operation,item.code==-65536 || item.reason==trace?"host.wait":"host-launch","fixture");
                SupportDiagnostics.End(operation,item.code,item.reason,item.error);
            }
            SupportDiagnostics.InitializeForTests(home,store);
            string reportPath=SupportDiagnostics.Export(Path.Combine(root,"report.zip"),home,game,"fixture");
            using (var report=ZipFile.OpenRead(reportPath)) {
                string body=Read(report,"REPORT.json"), human=Read(report,"SUMMARY.txt");
                Check(!(body+human+Read(report,"EVENTS.json")).Contains("TestPrivateAccount"), "privacy");
                var json = (Dictionary<string,object>)new JavaScriptSerializer().DeserializeObject(body);
                Check((string)json["antivirusVerdict"]=="not_obtained","no invented AV verdict");
                var all=(object[])json["operationsNewestFirst"];
                Check(all.Length==scenarios.Length,"operation count");
                for(int n=0;n<all.Length;n++) {
                    var row=(Dictionary<string,object>)all[n];
                    var expected=scenarios[scenarios.Length-1-n];
                    Check((string)row["category"]==expected.category,"wrong category: "+row["category"]+" expected "+expected.category);
                    Check(Convert.ToInt32(row["exitCode"])==expected.code,"original exit code lost");
                    if(n<=1)Check(Convert.ToInt32(row["nativeErrorCode"])==225+n,"lost native error");
                }
                Check(human.Contains("Код Windows: 225") && human.Contains("карантина"),"human guidance");
            }
            Check(!Directory.Exists(game),"game must not be touched");
            Console.WriteLine("PROTECTION_FLOW_PASS checks="+checks);
            return 0;
        } catch (Exception ex) {
            Console.Error.WriteLine(ex);
            return 1;
        }
    }
}
