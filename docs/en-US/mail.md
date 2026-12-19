# Mailboxes

With a mailbox connected, BrimDeck sends a notice when new mail arrives:

- The island and the notice list show the sender, subject and a preview. When you open a message, BrimDeck shows the saved text first and loads rich text automatically by default.
- It carries the mail service's icon; mail from an "Other mailbox" shows an envelope, under the domain of its address (company.com, for example).
- A verification code in the mail can be copied with the "Copy code" button (Settings › Notices › Mailboxes › Recognize verification codes, on by default).
- "Open mailbox" opens the mailbox's website in the browser.

If you already use a mail app such as Outlook, Foxmail or Thunderbird, or have turned on notifications for webmail in the browser, you do not need to connect a mailbox: those Windows notifications already show on the notices page (see [Notices](notices.md)). Connecting a mailbox is for when you would rather not keep a mail app running.

## Reading mail

Right-click the message to copy its text or a selection. Web addresses in plain text emails also appear in blue. Click an address to open it. Right-click a link or a linked image and choose “Copy link” to copy the destination.

Choose a preferred format under Settings › Notices › Mailboxes. The setting applies to new and older messages.

- **Rich text** (default) loads the HTML body automatically, including headings, lists, quotes and links. You can read and copy the saved text while “Loading rich text…” appears in the upper right. If loading fails, click the message there to retry.
- **Plain text** skips automatic rich text and image loading. Right-click the body and choose “Show as rich text” to load it. Choose “Show as plain text” to switch back. Switching formats for one message leaves your preference unchanged.

The saved text remains available if a message has no HTML body or has left the inbox.

“Load email images” under Settings › Notices › Mailboxes is off by default. A placeholder marked “[Image]” includes the image description when available. Turn the setting on to load inline and remote images when you open HTML mail. Images that fail to load keep their placeholders. BrimDeck skips images marked as one or two pixels wide or high.

## Adding a mailbox

1. Open Settings › Notices › Mailboxes and choose "Add mailbox".
2. Type your email address. BrimDeck recognizes the mail service from the address' domain; once it has, press Enter to go on, and the address is carried to the next step. You can also choose the service in the list, or type its name to filter the list. For a work, school or self-hosted mailbox, choose "Other mailbox" under the list.
3. Follow the steps in the window to generate an authorization code (or app password) on the service's website, enter the code and choose "Connect". The button at the right of the code field shows what you typed.

BrimDeck signs in once with what you entered and saves the mailbox only after that worked.

| Service | What to enter | Where to get it |
|---|---|---|
| QQ Mail (qq.com, foxmail.com) | Authorization code (授权码) | QQ Mail website, 设置 › 账号与安全 › 安全设置: under POP3/IMAP/SMTP/Exchange/CardDAV 服务, choose 开启服务 and generate a code |
| NetEase Mail (163.com, 126.com, yeah.net) | Authorization code (授权码) | NetEase Mail website, 设置 › POP3/SMTP/IMAP: turn on the IMAP/SMTP service |
| Tencent Exmail | The mailbox password; with 安全登录 on, a client password (客户端专用密码) | Exmail website, 设置 › 收发信设置 to turn on IMAP; the client password under 设置 › 邮箱绑定 |
| Sina Mail | Authorization code (授权码) | Sina Mail website, 设置 › 客户端pop/imap/smtp |
| iCloud Mail | App-specific password | account.apple.com, Sign-In and Security › App-Specific Passwords; needs two-factor authentication |
| Gmail | App password | myaccount.google.com/apppasswords; needs 2-Step Verification; work or school accounts may not offer it |
| 139 Mail | Authorization code (授权码); it expires after 90 days, get a new one then and enter it again | 139 Mail website, 设置 › 账号与安全 › 邮箱协议设置: tick 开启IMAP/SMTP服务 and save, then choose 获取授权码 |
| 189 Mail | Client password (客户端专用密码) | 189 Mail website, 设置 › 安全: choose 生成客户端专用密码; the IMAP/POP3/SMTP service has to be on |
| Sohu Mail | Separate password (独立密码) | Sohu Mail website: turn on IMAP under 选项 › 设置 › 邮件服务, and get the password under 邮箱服务 |
| Alibaba Cloud Mail (aliyun.com) | The mailbox password | Alibaba Cloud Mail website, 邮箱设置 › POP设置: turn on POP/IMAP代收功能 |
| NetEase VIP Mail (vip.163.com, vip.126.com, 188.com) | Authorization code (授权码) | Its website, 设置 › 常规设置 › POP3/SMTP/IMAP: turn on the IMAP/SMTP service |
| Alibaba Mail (company mail) | Client security password (三方客户端安全密码); with that option off, the mailbox password | Alibaba Mail website, 设置 › 查看更多设置 › 账户与安全 › 账户安全: turn on 三方客户端安全密码 and generate one. The administrator has to allow third-party clients; a newly opened company mailbox does not by default |
| NetEase Business Mail | The mailbox password; with 客户端授权码 on, that code | Its website, 设置 › 客户端设置: check that 启用 IMAP 服务 is ticked; the code is generated under 客户端授权码 |
| Feishu Mail, Lark Mail | Dedicated password | Feishu or Lark desktop app, Settings › Email › Third-party email client login; it cannot be generated on a phone or on the web. The administrator has to allow third-party email clients |
| 263 Business Mail | The mailbox password; with 客户端授权码 on, that code | Its website, profile photo at the top right › 设置 › 账号安全 |
| Yahoo Mail, AOL Mail | App password | The Account Security page of each; some Yahoo accounts have no option to create an app password and cannot be connected |
| Yandex Mail | App password | First tick IMAP and App passwords and OAuth tokens under Email clients in the mail settings, then create one on the App passwords page of Yandex ID |
| Mail.ru | Password for external apps | Its website, Настройки → Все настройки → Безопасность → Пароли для внешних приложений; the account needs a phone number linked |
| Fastmail | App password | Its website, Settings → Privacy & Security → Manage app passwords and access; the Basic plan does not include IMAP |
| Other mailbox | Password or authorization code, and the IMAP server (host name only); where the mailbox signs in with another name (an employee ID, for example), that user name | The mailbox's web settings or its administrator |

Tencent Exmail, Alibaba Mail, NetEase Business Mail, Feishu Mail, Lark Mail and 263 Business Mail use the company's own domain, so BrimDeck cannot tell them from the address; choose them in the list. NetEase Business Mail has two servers (imaphz.qiye.163.com and imap.qiye.163.com), and an address does not say which one its mailbox is on: BrimDeck connects to the first, tries the other with the same password when the sign-in is refused, and remembers the one that worked.

A mailbox that is not in the list (Zoho, GMX or Naver, for example) can be connected under "Other mailbox" as long as it offers IMAP on port 993. Proton Mail, Tuta and HEY do not offer such a connection to other programs and cannot be connected.

Outlook, Hotmail and Microsoft 365 mailboxes take neither a password nor a code; they connect by signing in to the Microsoft account:

1. In Outlook on the web, open Settings at the top right, go to Mail › Forwarding and IMAP and turn on Let devices and apps use IMAP. Microsoft says IMAP is off by default for personal accounts; skip this step if it is already on. For a work or school account, IMAP is controlled by its administrator.
2. In BrimDeck, choose Outlook, then Sign in in the browser. While BrimDeck waits, "Cancel" stops the waiting.
3. On the Microsoft page that opens in the browser, sign in to the account to connect and accept the request. When the page says you are signed in, go back to BrimDeck. BrimDeck connects the mailbox of the account you signed in to on that page.

The consent page calls this permission read and write access to your mail. That is how Microsoft describes IMAP access, and there is no read-only version to ask for. BrimDeck opens the inbox read-only and does not change, move or delete mail.

BrimDeck has not been through Microsoft's publisher verification, so the sign-in page shows its publisher as unverified. If a work or school account asks for administrator approval, an administrator of that organization has to approve BrimDeck once. BrimDeck keeps only the sign-in credential Microsoft gives it, never the account password.

Only encrypted connections on port 993 (IMAP over TLS) are supported.

## The list of mailboxes

Each mailbox has a row: the service's icon and the address, and under them the state of its connection, followed by the service (for an "Other mailbox", its IMAP server) and when mail last came.

| State | Meaning |
|---|---|
| Connected | New mail is being received |
| Connecting… | Signing in |
| Connection lost; trying again shortly | The network or the server is unavailable for now. BrimDeck tries again after 5 seconds, 15 seconds, 1 minute, then every 5 minutes |
| Sign-in refused | The server refused the sign-in: the code no longer works (after a password change, for example) or IMAP was turned off. BrimDeck stops trying by itself, since repeated failures can get an account restricted; choose "Enter again" after the state (for Outlook, "Sign in again") for a new code, or "Retry" |
| Receiving is off | The mailbox is paused with its Receive switch and not connected |

At the right of each row, as on the Apps page:

- Island: when off, new mail only goes to the notices page and does not show on the island.
- Receive: when off, the mailbox is disconnected and no new mail comes in; the code stays on this PC, so turning it on again connects it.
- The × removes the mailbox and deletes the code saved on this PC.

The arrow beside the address opens the row, which shows the IMAP server, and the sign-in name where it is not the email address (an employee ID, say). Its "Connect again" takes a new code, or signs in again, at any time, not only after the sign-in was refused.

## When you are told

- Only unread mail that arrives after the connection is made. Mail already in the inbox when the mailbox is added, or when BrimDeck starts, is not announced.
- Mail that arrived while the PC slept or was offline is listed unread on the notices page once the connection is back, without popping up (this holds for any mail more than 10 minutes old when BrimDeck learns of it).
- Each mail takes its own row on the notices page; several mails from one sender are not put together.
- At most the latest 20 at a time.
- With both switches of notices off, mailboxes are not connected.

Where the server pushes (IMAP IDLE), new mail is usually announced within seconds; BrimDeck also looks every 60 seconds, since some services do not always push.

## Privacy

- BrimDeck connects straight to the mailbox's own server; nothing goes through a relay.
- When new mail arrives, BrimDeck reads the sender, subject, time and body. Notice history stores up to 20,000 characters of plain text. For a body part larger than 1 MB, it stores only a preview. If the saved text is incomplete, opening the message fetches the body from the inbox. Rich text is limited to 20,000 characters. HTML parts larger than 1 MB appear as plain text.
- When you view HTML mail, BrimDeck reads the HTML body from the inbox and caches rich text only in memory. With “Load email images” on, it also reads inline images from the inbox and requests remote images directly from their hosts. These requests can tell senders that you opened the message. BrimDeck does not download attachments.
- The inbox is opened read-only: nothing is marked read, sent, moved or deleted.
- The code is stored with Windows' encryption for the current user (DPAPI) in `%LOCALAPPDATA%\BrimDeck\secrets.dat`; `settings.json` holds only the address and the service's name. An exported configuration does not contain the code, so it has to be entered again after importing on another PC.
- Mail notices go into the notice history like every other notice, encrypted on this PC; see [Notices](notices.md#privacy) for how long they are kept.

IMAP is spoken with MailKit (MIT license; see ThirdPartyNotices.txt).
