; Keep the order and preference codes in sync with UiLanguage.cs.
[Languages]
Name: "vietnamese"; MessagesFile: "Vietnamese.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "chinesesimplified"; MessagesFile: "ChineseSimplified.isl"
Name: "chinesetraditional"; MessagesFile: "ChineseTraditional.isl"
Name: "korean"; MessagesFile: "compiler:Languages\Korean.isl"
Name: "japanese"; MessagesFile: "compiler:Languages\Japanese.isl"

[CustomMessages]
vietnamese.ViewerLanguageCode=vi
vietnamese.ViewerInstallInfo=Bản xem thử cho từng người dùng. Không chạy dịch vụ nền và không tự khởi động.
vietnamese.ViewerCompatibility=Kiểm tra tương thích
vietnamese.ViewerWindowsRequired=Bản thử nghiệm này hỗ trợ Windows 7 SP1, Windows 10 từ phiên bản 1809 và Windows 11.
vietnamese.ViewerDotNetRequired=Windows 7 SP1 cần Microsoft .NET Framework 4.8. Hãy cài thành phần này rồi chạy lại bộ cài 3TViewer.
vietnamese.ViewerDataFolder=3TViewer vẫn còn dữ liệu trong thư mục sau.
vietnamese.ViewerRemoveData=Bạn có muốn xóa danh tính thiết bị, mật khẩu tạm thời và toàn bộ lịch sử không?
vietnamese.ViewerKeepData=Thao tác này không thể hoàn tác. Chọn Không để giữ lại dữ liệu.

english.ViewerLanguageCode=en
english.ViewerInstallInfo=Per-user preview. No background service or automatic startup.
english.ViewerCompatibility=Compatibility check
english.ViewerWindowsRequired=This preview supports Windows 7 SP1, Windows 10 version 1809 or later, and Windows 11.
english.ViewerDotNetRequired=Windows 7 SP1 requires Microsoft .NET Framework 4.8. Install it and run 3TViewer Setup again.
english.ViewerDataFolder=3TViewer data remains in the following folder.
english.ViewerRemoveData=Delete the device identity, temporary password and all history?
english.ViewerKeepData=This cannot be undone. Choose No to keep the data.

chinesesimplified.ViewerLanguageCode=zh-Hans
chinesesimplified.ViewerInstallInfo=仅为当前用户安装的预览版。无后台服务，不会自动启动。
chinesesimplified.ViewerCompatibility=兼容性检查
chinesesimplified.ViewerWindowsRequired=此预览版支持 Windows 7 SP1、Windows 10 版本 1809 及更高版本和 Windows 11。
chinesesimplified.ViewerDotNetRequired=Windows 7 SP1 需要 Microsoft .NET Framework 4.8。请先安装该组件，然后重新运行 3TViewer 安装程序。
chinesesimplified.ViewerDataFolder=以下文件夹中仍保留着 3TViewer 数据。
chinesesimplified.ViewerRemoveData=是否删除设备标识、临时密码和所有历史记录？
chinesesimplified.ViewerKeepData=此操作无法撤销。选择“否”可保留数据。

chinesetraditional.ViewerLanguageCode=zh-Hant
chinesetraditional.ViewerInstallInfo=僅為目前使用者安裝的預覽版。無背景服務，不會自動啟動。
chinesetraditional.ViewerCompatibility=相容性檢查
chinesetraditional.ViewerWindowsRequired=此預覽版支援 Windows 7 SP1、Windows 10 版本 1809 以上及 Windows 11。
chinesetraditional.ViewerDotNetRequired=Windows 7 SP1 需要 Microsoft .NET Framework 4.8。請先安裝此元件，再重新執行 3TViewer 安裝程式。
chinesetraditional.ViewerDataFolder=下列資料夾中仍保留著 3TViewer 資料。
chinesetraditional.ViewerRemoveData=要刪除裝置識別碼、臨時密碼和所有歷程記錄嗎？
chinesetraditional.ViewerKeepData=此操作無法復原。選擇「否」可保留資料。

korean.ViewerLanguageCode=ko
korean.ViewerInstallInfo=현재 사용자용 미리 보기 버전입니다. 백그라운드 서비스나 자동 시작 기능을 사용하지 않습니다.
korean.ViewerCompatibility=호환성 검사
korean.ViewerWindowsRequired=이 미리 보기 버전은 Windows 7 SP1, Windows 10 버전 1809 이상 및 Windows 11을 지원합니다.
korean.ViewerDotNetRequired=Windows 7 SP1에는 Microsoft .NET Framework 4.8이 필요합니다. 설치한 후 3TViewer 설치 프로그램을 다시 실행하세요.
korean.ViewerDataFolder=다음 폴더에 3TViewer 데이터가 남아 있습니다.
korean.ViewerRemoveData=기기 식별 정보, 임시 비밀번호 및 모든 기록을 삭제하시겠습니까?
korean.ViewerKeepData=삭제한 데이터는 복구할 수 없습니다. 유지하려면 아니요를 선택하세요.

japanese.ViewerLanguageCode=ja
japanese.ViewerInstallInfo=現在のユーザー用のプレビュー版です。バックグラウンドサービスや自動起動は使用しません。
japanese.ViewerCompatibility=互換性の確認
japanese.ViewerWindowsRequired=このプレビュー版は Windows 7 SP1、Windows 10 バージョン 1809 以降、Windows 11 に対応しています。
japanese.ViewerDotNetRequired=Windows 7 SP1 には Microsoft .NET Framework 4.8 が必要です。インストール後、3TViewer セットアップをもう一度実行してください。
japanese.ViewerDataFolder=次のフォルダーに 3TViewer のデータが残っています。
japanese.ViewerRemoveData=デバイスの識別情報、一時パスワード、すべての履歴を削除しますか？
japanese.ViewerKeepData=この操作は元に戻せません。データを残すには「いいえ」を選択してください。

[Code]
var
  ViewerLanguageChosen: Boolean;
  ViewerSelectedCode: String;

function ViewerHasProfile(const Folder: String): Boolean;
begin
  Result := FileExists(Folder + '\identity.dpapi') or FileExists(Folder + '\service-profile.json');
end;

function ViewerPreference(const LocalData: String): String;
var
  Folder, Legacy: String;
begin
  // Match ProfilePaths.DefaultRoot.
  Folder := LocalData + '\3TView';
  Legacy := LocalData + '\NovaRemote';
  if (not ViewerHasProfile(Folder)) and ViewerHasProfile(Legacy) then
    Folder := Legacy;
  Result := Folder + '\language.txt';
end;

procedure InitializeViewerLanguage(const LocalData: String);
var
  Preference: String;
begin
  Preference := ViewerPreference(LocalData);
  if FileExists(Preference) and (WizardSilent or not ViewerLanguageChosen) then Exit;
  if ViewerSelectedCode = '' then ViewerSelectedCode := CustomMessage('ViewerLanguageCode');
  if not ForceDirectories(ExtractFileDir(Preference)) or
     not SaveStringToFile(Preference, AnsiString(ViewerSelectedCode), False) then
    Log('Could not initialize the 3TViewer language preference.');
end;
