using System;
using System.Linq;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using System.Web.Script.Serialization;

public class TelegramDialog {
    public long User, Chat; public string Prompt;
    public string Step, Machine, Priority, LastEvent, LastReply;
}
public partial class Shop {
    public List<TelegramDialog> TelegramDialogs=new List<TelegramDialog>();
    public long TelegramOffset;
    public long TelegramBotId;
    public string Answer(long uid,string mid,string input) {
        return Answer(uid,0,mid,input,null);
    }
    public TelegramDialog DialogFor(long uid,long chat) { return TelegramDialogs.FirstOrDefault(x=>x.User==uid && x.Chat==chat); }
    public bool AcceptGroup(long uid,long chat,string mid,string text,string replyTo) {
        var d=DialogFor(uid,chat);
        string cmd=(text??"").Trim().ToLowerInvariant();
        return cmd=="/new" || cmd=="/help" || cmd=="/my" || (d!=null && (d.LastEvent==mid ||
            (d.Step!=null && (cmd=="/cancel" || (!String.IsNullOrEmpty(replyTo) && replyTo==d.Prompt)))));
    }
    public string Answer(long uid,long chat,string mid,string input,string replyTo) {
        if(chat!=0 && !AcceptGroup(uid,chat,mid,input,replyTo))return null;
        var d=DialogFor(uid,chat);
        if(d==null){d=new TelegramDialog{User=uid,Chat=chat};TelegramDialogs.Add(d);}
        if(d.LastEvent==mid)return d.LastReply;
        string text=(input??"").Trim();
        string answer;
        if(chat!=0 && (text.Equals("/my",StringComparison.OrdinalIgnoreCase) || text.Equals("/help",StringComparison.OrdinalIgnoreCase)))
            answer="Для заявки отправьте /new в этот чат. Список своих заявок можно посмотреть командой /my в личном диалоге с ботом.";
        else {
            answer=HandleText(d,text);
            if(chat!=0){
                d.Prompt=null;
                if(d.Step!=null)answer+="\nВыберите «Ответить» на это сообщение бота.";
                else if(answer.Contains("Проверить статус: /my"))answer=answer.Replace("Проверить статус: /my","Статус — в личке с ботом по /my.");
            }
        }
        d.LastEvent=mid; d.LastReply=answer; return answer;
    }
    string HandleText(TelegramDialog d,string text){
        string cmd=text.ToLowerInvariant();
        if(cmd=="/start" || cmd=="/help" || cmd=="/cancel"){
            d.Step=null;return "Цифровой цех. /new — заявка на ремонт, /my — мои заявки, /cancel — отменить ввод.";
        }
        if(cmd=="/my"){
            var mine=Tickets.Where(t=>t.TelegramOwner==d.User).OrderByDescending(t=>t.Id).Take(12).Select(t=>"№"+t.Id+" · "+t.Machine+" · "+t.Status).ToArray();
            return mine.Length==0?"У вас пока нет заявок. Начните с /new.":String.Join("\n",mine);
        }
        if(cmd=="/new"){
            d.Step="machine";return "Введите инвентарный номер станка:\n"+String.Join("\n",Machines.Select(m=>m.Number+" · "+m.Name));
        }
        if(d.Step=="machine"){
            var m=Machines.FirstOrDefault(x=>String.Equals(x.Number,text,StringComparison.OrdinalIgnoreCase));
            if(m==null)return "Станок не найден. Введите номер из списка, например P-101.";
            d.Machine=m.Number;d.Step="priority";return "Выберите срочность цифрой: 1 — Авария, 2 — Срочно, 3 — Планово.";
        }
        if(d.Step=="priority"){
            int ix;if(!Int32.TryParse(text,out ix)||ix<1||ix>3)return "Введите 1, 2 или 3.";
            d.Priority=new[]{"Авария","Срочно","Планово"}[ix-1];d.Step="description";return "Опишите неисправность одним сообщением.";
        }
        if(d.Step=="description"){
            if(text.Length<3||text.Length>2000||text.StartsWith("/"))return "Введите описание длиной от 3 до 2000 символов или /cancel.";
            var m=Machines.Single(x=>x.Number==d.Machine);
            var t=Add(m,text,d.Priority,"Ремонт","Telegram "+d.User);t.TelegramOwner=d.User;d.Step=null;
            return "Принята заявка №"+t.Id+" · "+m.Name+" · "+t.Priority+". Проверить статус: /my";
        }
        return "Для новой заявки отправьте /new. Для проверки статуса — /my.";
    }
}
partial class Desk {
    volatile bool botClosing;
    static IDictionary<string,object> Obj(IDictionary<string,object> parent,string key){
        object value;return parent!=null && parent.TryGetValue(key,out value)?value as IDictionary<string,object>:null;
    }
    static string Val(IDictionary<string,object> parent,string key){
        object value;return parent!=null && parent.TryGetValue(key,out value)?Convert.ToString(value):null;
    }
    void EnableTelegram(){
        string token=Environment.GetEnvironmentVariable("PRINTWORKS_TELEGRAM_TOKEN");
        if(String.IsNullOrWhiteSpace(token))return;
        if(!System.Text.RegularExpressions.Regex.IsMatch(token,@"\A[0-9]+:[A-Za-z0-9_-]+\z")){
            MessageBox.Show("Проверьте формат токена Telegram.");return;
        }
        var users=new HashSet<long>();
        foreach(string str in (Environment.GetEnvironmentVariable("PRINTWORKS_TELEGRAM_USERS")??"").Split(',')){
            long user;if(Int64.TryParse(str.Trim(),out user)&&user>0)users.Add(user);
        }
        if(users.Count==0){MessageBox.Show("Для Telegram укажите ID сотрудников в PRINTWORKS_TELEGRAM_USERS.");return;}
        FormClosing+=(s,e)=>botClosing=true;
        Shown+=(s,e)=>{var thread=new Thread(()=>PollTelegram(token,users)){IsBackground=true};thread.Start();};
    }
    void PersistBot(Action action){
        try{action();shop.Save(path);}
        catch{shop=Shop.Load(path);throw;}
        Render();
    }
    static IDictionary<string,object> TelegramRequest(string token,string route,string body){
        var req=(HttpWebRequest)WebRequest.Create("https://api.telegram.org/bot"+token+"/"+route);
        req.AllowAutoRedirect=false;req.Timeout=45000;
        if(body!=null){
            req.Method="POST";req.ContentType="application/json; charset=utf-8";
            byte[] bytes=Encoding.UTF8.GetBytes(body);using(var s=req.GetRequestStream())s.Write(bytes,0,bytes.Length);
        }
        using(var response=req.GetResponse())using(var reader=new StreamReader(response.GetResponseStream()))
            return new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(reader.ReadToEnd());
    }
    internal static string CommandText(string text, string username) {
        if (text == null || !text.StartsWith("/")) return text;
        int split = text.IndexOfAny(new[] {' ', '\n', '\t'});
        string command = split < 0 ? text : text.Substring(0, split);
        int at = command.IndexOf('@');
        if (at < 0) return text;
        if (!command.Substring(at + 1).Equals(username, StringComparison.OrdinalIgnoreCase)) return null;
        return command.Substring(0, at) + (split < 0 ? "" : text.Substring(split));
    }

    void ProcessUpdate(string token, string username, HashSet<long> users, IDictionary<string,object> update) {
        var message = Obj(update, "message");
        var sender = Obj(message, "from");
        var chat = Obj(message, "chat");
        string type = Val(chat, "type");
        bool group = type == "group" || type == "supergroup";
        long uid, chatId;
        if ((!group && type != "private") || Obj(message,"sender_chat") != null ||
            !long.TryParse(Val(sender,"id"), out uid) || !long.TryParse(Val(chat,"id"), out chatId) ||
            String.Equals(Val(sender,"is_bot"), "true", StringComparison.OrdinalIgnoreCase)) return;
        string input = CommandText(Val(message, "text"), username);
        if (String.IsNullOrWhiteSpace(input)) return;
        string mid = Val(message, "message_id");
        long dialogChat = group ? chatId : 0;
        var outgoing = new Dictionary<string,object>();
        if (!group && input.Trim() == "/id") {
            outgoing["text"] = "Ваш Telegram ID: " + uid;
        } else {
            if (!users.Contains(uid)) return;
            string replyTo = Val(Obj(message, "reply_to_message"), "message_id");
            string eventId = Val(update,"update_id");
            bool question = false;
            string reply = (string)Invoke(new Func<string>(() => {
                if (group && !shop.AcceptGroup(uid,dialogChat,eventId,input,replyTo)) return null;
                string result = null;
                var d = shop.DialogFor(uid,dialogChat);
                if (d != null && d.LastEvent == eventId) result = d.LastReply;
                else PersistBot(() => result = shop.Answer(uid,dialogChat,eventId,input,replyTo));
                string cmd = input.Trim().ToLowerInvariant();
                question = group && shop.DialogFor(uid,dialogChat).Step != null && cmd != "/my" && cmd != "/help";
                return result;
            }));
            if (reply == null) return;
            outgoing["text"] = reply;
            if (group) {
                outgoing["reply_parameters"] = new {message_id = int.Parse(mid)};
                if (question) outgoing["reply_markup"] = new {force_reply = true, selective = true};
                if (message.ContainsKey("message_thread_id")) outgoing["message_thread_id"] = message["message_thread_id"];
            }
        }
        outgoing["chat_id"] = chatId;
        var sent = TelegramRequest(token,"sendMessage",new JavaScriptSerializer().Serialize(outgoing));
        if (outgoing.ContainsKey("reply_markup")) {
            string prompt = Val(Obj(sent,"result"),"message_id");
            if (prompt == null) throw new InvalidDataException("Нет номера сообщения Telegram");
            Invoke(new Action(() => PersistBot(() => shop.DialogFor(uid,dialogChat).Prompt = prompt)));
        }
    }

    void PollTelegram(string token, HashSet<long> users) {
        ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
        string username = null;
        long offset = 0;
        var json = new JavaScriptSerializer();
        while (!botClosing) {
            try {
                if (username == null) {
                    var me = Obj(TelegramRequest(token,"getMe",null),"result");
                    long botId = long.Parse(Val(me,"id"));
                    offset = (long)Invoke(new Func<long>(() => {
                        if (shop.TelegramBotId != botId) PersistBot(() => {
                            shop.TelegramBotId = botId;
                            shop.TelegramOffset = 0;
                            shop.TelegramDialogs.Clear();
                        });
                        return shop.TelegramOffset;
                    }));
                    username = Val(me,"username");
                    BeginInvoke(new Action(() => Text = "Цифровой цех · Telegram @" + username));
                }
                var batch = TelegramRequest(token,"getUpdates",json.Serialize(new {
                    offset = offset, timeout = 25, limit = 20, allowed_updates = new[] {"message"}
                }));
                foreach (var raw in (System.Collections.IEnumerable)batch["result"]) {
                    var update = (IDictionary<string,object>)raw;
                    long next = long.Parse(Val(update,"update_id")) + 1;
                    try { ProcessUpdate(token,username,users,update); }
                    catch (WebException e) {
                        var response = e.Response as HttpWebResponse;
                        // A deleted reply target or a blocked bot cannot receive this answer.
                        if (response == null || (response.StatusCode != HttpStatusCode.BadRequest &&
                            response.StatusCode != HttpStatusCode.Forbidden)) throw;
                        response.Dispose();
                    }
                    Invoke(new Action(() => PersistBot(() => shop.TelegramOffset = next)));
                    offset = next;
                }
                BeginInvoke(new Action(() => Text = "Цифровой цех · Telegram @" + username));
            } catch (Exception ex) {
                if (botClosing) return;
                var web = ex as WebException;
                var response = web == null ? null : web.Response as HttpWebResponse;
                string reason = response == null ? ex.GetType().Name : ((int)response.StatusCode).ToString();
                if (response != null) response.Dispose();
                try { BeginInvoke(new Action(() => Text = "Цифровой цех · ошибка Telegram (" + reason + "), повтор через 10 с")); }
                catch (InvalidOperationException) { return; }
                Thread.Sleep(10000);
            }
        }
    }
}
