// This PNG contains the six flags rendered by MainWindow.Flag at 4x.
// Keep it at the start of the archive so the first page loads immediately.
[Files]
Source: "LanguageFlags.png"; Flags: dontcopy nocompression

[Code]
const
  LanguageCount = 6;
  // Same light palette and measurements as MainWindow.LanguageMenu (BGR).
  LineColor = $E8DED3;
  PaleBlue = $FCF6EB;
  HoverColor = $EDEAE8;
  InkColor = $473521;
  ChevronColor = $7E6B56;
  TickColor = $BF7908;

type
  TPickerPoint = record
    X, Y: Integer;
  end;
  TViewerChoice = record
    Id, Code, Title, Heading, Detail, Shortcut, ForwardText, CancelText, WindowTitle: String;
    BackText, Ready, ReadyDetail, ReadyHint, InstallText, ProgressText, WaitText: String;
    Done, DoneDetail, Launch, FinishText, CancelQuestion: String;
    Tile: TBitmapButton;
  end;

var
  Choices: array[0..5] of TViewerChoice;
  CurrentChoice, HotChoice: Integer;
  FlagStrip: TBitmap;
  FlagButton: TBitmapButton;
  FlagMenu, ClickAway: TPanel;
  MenuFrame: TBitmapImage;
  HoverTimer, HoverProc: THandle;

function PickerSetTimer(Wnd: HWND; Id: THandle; Interval: Cardinal; Callback: THandle): THandle;
  external 'SetTimer@user32.dll stdcall';
function PickerKillTimer(Wnd: HWND; Id: THandle): Boolean;
  external 'KillTimer@user32.dll stdcall';
function PickerCursor(var Pt: TPickerPoint): Boolean;
  external 'GetCursorPos@user32.dll stdcall';
function PickerToClient(Wnd: HWND; var Pt: TPickerPoint): Boolean;
  external 'ScreenToClient@user32.dll stdcall';

function SetStretchBltMode(DC: THandle; Mode: Integer): Integer;
  external 'SetStretchBltMode@gdi32.dll stdcall';
function StretchBlt(Dest: THandle; X, Y, W, H: Integer; Source: THandle;
  SX, SY, SW, SH: Integer; Mode: Cardinal): Boolean;
  external 'StretchBlt@gdi32.dll stdcall';

procedure AddChoice(I: Integer; const Id, Code, Title, Heading, Detail,
  Shortcut, ForwardText, CancelText, WindowTitle: String);
begin
  Choices[I].Id := Id;
  Choices[I].Code := Code;
  Choices[I].Title := Title;
  Choices[I].Heading := Heading;
  Choices[I].Detail := Detail;
  Choices[I].Shortcut := Shortcut;
  Choices[I].ForwardText := ForwardText;
  Choices[I].CancelText := CancelText;
  Choices[I].WindowTitle := WindowTitle;
end;

procedure AddWizardText(I: Integer; const BackText, Ready, ReadyDetail, ReadyHint,
  InstallText, ProgressText, WaitText, Done, DoneDetail, Launch, FinishText, CancelQuestion: String);
begin
  Choices[I].BackText := BackText;
  Choices[I].Ready := Ready;
  Choices[I].ReadyDetail := ReadyDetail;
  Choices[I].ReadyHint := ReadyHint;
  Choices[I].InstallText := InstallText;
  Choices[I].ProgressText := ProgressText;
  Choices[I].WaitText := WaitText;
  Choices[I].Done := Done;
  Choices[I].DoneDetail := DoneDetail;
  Choices[I].Launch := Launch;
  Choices[I].FinishText := FinishText;
  Choices[I].CancelQuestion := CancelQuestion;
end;

procedure LoadViewerChoices;
begin
  AddChoice(0, 'vietnamese', 'vi', 'Tiếng Việt', 'Tùy chọn cài đặt',
    'Chọn ngôn ngữ và lối tắt cho 3TViewer.', 'Tạo lối tắt trên màn hình nền',
    '&Tiếp theo', 'Hủy', 'Cài đặt – 3TViewer');
  AddChoice(1, 'english', 'en', 'English', 'Setup options',
    'Choose a language and shortcut for 3TViewer.', 'Create a desktop shortcut',
    '&Next', 'Cancel', 'Setup – 3TViewer');
  AddChoice(2, 'chinesesimplified', 'zh-Hans', '简体中文', '安装选项',
    '选择 3TViewer 的语言和快捷方式。', '创建桌面快捷方式',
    '下一步(&N)', '取消', '安装 3TViewer');
  AddChoice(3, 'chinesetraditional', 'zh-Hant', '繁體中文', '安裝選項',
    '選擇 3TViewer 的語言和捷徑。', '建立桌面捷徑',
    '下一步(&N)', '取消', '安裝 3TViewer');
  AddChoice(4, 'korean', 'ko', '한국어', '설치 옵션',
    '3TViewer의 언어와 바로 가기를 선택하세요.', '바탕 화면에 바로 가기 만들기',
    '다음(&N)', '취소', '3TViewer 설치');
  AddChoice(5, 'japanese', 'ja', '日本語', 'インストールの設定',
    '3TViewer の言語とショートカットを選択してください。', 'デスクトップにショートカットを作成する',
    '次へ(&N)', 'キャンセル', '3TViewer セットアップ');
  AddWizardText(0, '&Quay lại', 'Sẵn sàng cài đặt', 'Kiểm tra các tùy chọn của bạn.',
    'Chọn Cài đặt để tiếp tục.', '&Cài đặt', 'Đang cài đặt 3TViewer', 'Vui lòng đợi trong giây lát.',
    'Đã cài đặt 3TViewer', '3TViewer đã sẵn sàng để sử dụng.', 'Mở 3TViewer', '&Hoàn tất', 'Bạn muốn hủy cài đặt 3TViewer?');
  AddWizardText(1, '&Back', 'Ready to install', 'Review your choices.',
    'Select Install to continue.', '&Install', 'Installing 3TViewer', 'Please wait a moment.',
    'Installation complete', '3TViewer is ready to use.', 'Open 3TViewer', '&Finish', 'Cancel 3TViewer setup?');
  AddWizardText(2, '上一步(&B)', '准备安装', '请确认安装选项。',
    '点击“安装”继续。', '安装(&I)', '正在安装 3TViewer', '请稍候。',
    '安装完成', '3TViewer 已可使用。', '启动 3TViewer', '完成(&F)', '要取消安装 3TViewer 吗？');
  AddWizardText(3, '上一步(&B)', '準備安裝', '請確認安裝選項。',
    '按一下「安裝」繼續。', '安裝(&I)', '正在安裝 3TViewer', '請稍候。',
    '安裝完成', '3TViewer 已可使用。', '啟動 3TViewer', '完成(&F)', '要取消安裝 3TViewer 嗎？');
  AddWizardText(4, '이전(&B)', '설치 준비 완료', '선택한 옵션을 확인하세요.',
    '계속하려면 설치를 선택하세요.', '설치(&I)', '3TViewer 설치 중', '잠시 기다려 주세요.',
    '설치 완료', '이제 3TViewer를 사용할 수 있습니다.', '3TViewer 실행', '마침(&F)', '3TViewer 설치를 취소하시겠습니까?');
  AddWizardText(5, '戻る(&B)', 'インストールの準備完了', '選択した設定を確認してください。',
    '続行するには「インストール」をクリックしてください。', 'インストール(&I)', '3TViewer をインストール中', 'しばらくお待ちください。',
    'インストール完了', '3TViewer を使用できるようになりました。', '3TViewer を起動する', '完了(&F)', '3TViewer のインストールを中止しますか？');
end;

// Draw borders and glyphs at 3x, then draw the labels at native DPI.
procedure PaintFace(Image: TBitmap; Width, Height, Radius: Integer;
  FillColor, EdgeColor: TColor; Chevron, Tick: Boolean);
var
  Large: TBitmap;
  C: TCanvas;
  X, Y: Integer;
begin
  Image.Width := Width;
  Image.Height := Height;
  Large := TBitmap.Create;
  try
    Large.Width := Width * 3;
    Large.Height := Height * 3;
    C := Large.Canvas;
    C.Brush.Color := clWhite;
    C.Pen.Color := clWhite;
    C.Rectangle(0, 0, Large.Width, Large.Height);
    C.Brush.Color := FillColor;
    C.Pen.Color := EdgeColor;
    C.Pen.Width := 3;
    C.RoundRect(1, 1, Large.Width-1, Large.Height-1, ScaleX(Radius*6), ScaleY(Radius*6));
    Y := Large.Height div 2;
    if Chevron then begin
      X := Large.Width - ScaleX(43);
      C.Pen.Color := ChevronColor;
      C.Pen.Width := ScaleX(4);
      C.MoveTo(X-ScaleX(11), Y-ScaleY(4));
      C.LineTo(X, Y+ScaleY(6));
      C.LineTo(X+ScaleX(11), Y-ScaleY(4));
    end;
    if Tick then begin
      X := Large.Width - ScaleX(54);
      C.Pen.Color := TickColor;
      C.Pen.Width := ScaleX(5);
      C.MoveTo(X-ScaleX(18), Y);
      C.LineTo(X-ScaleX(6), Y+ScaleY(12));
      C.LineTo(X+ScaleX(18), Y-ScaleY(12));
    end;
    SetStretchBltMode(Image.Canvas.Handle, 4);
    StretchBlt(Image.Canvas.Handle, 0, 0, Width, Height, C.Handle, 0, 0,
      Large.Width, Large.Height, $00CC0020);
  finally
    Large.Free;
  end;
end;

procedure PaintFlag(Image: TBitmap; I, Left, Width: Integer);
var
  H: Integer;
begin
  H := Width*2 div 3;
  SetStretchBltMode(Image.Canvas.Handle, 4);
  StretchBlt(Image.Canvas.Handle, Left, (Image.Height-H) div 2, Width, H,
    FlagStrip.Canvas.Handle, I*144, 0, 144, 96, $00CC0020);
end;

procedure DrawLanguage(I: Integer);
var
  B: TBitmapButton;
  Fill: TColor;
  C: TCanvas;
begin
  B := Choices[I].Tile;
  Fill := clWhite;
  if I = HotChoice then Fill := HoverColor;
  if I = CurrentChoice then Fill := PaleBlue;
  PaintFace(B.Bitmap, B.Width, B.Height, 9, Fill, Fill, False, I = CurrentChoice);
  PaintFlag(B.Bitmap, I, ScaleX(10), ScaleX(30));
  C := B.Bitmap.Canvas;
  C.Brush.Color := Fill;
  C.Font.Color := InkColor;
  if I = CurrentChoice then C.Font.Name := 'Segoe UI Semibold'
  else C.Font.Name := 'Segoe UI';
  C.Font.Height := -ScaleY(13);
  C.TextOut(ScaleX(52), (B.Height-C.TextHeight(Choices[I].Title)) div 2, Choices[I].Title);
  B.Invalidate;
end;

procedure SetHotChoice(I: Integer);
var
  Old: Integer;
begin
  Old := HotChoice;
  if I = Old then Exit;
  HotChoice := I;
  if Old >= 0 then DrawLanguage(Old);
  if I >= 0 then DrawLanguage(I);
end;

procedure CloseFlags(Sender: TObject);
begin
  if HoverTimer <> 0 then begin
    PickerKillTimer(0, HoverTimer);
    HoverTimer := 0;
  end;
  FlagMenu.Hide;
  ClickAway.Hide;
  SetHotChoice(-1);
end;

// TBitmapButton has no mouse-enter event. Sample only while the menu is open.
procedure MenuHover(Wnd: HWND; Msg: Cardinal; Id: THandle; Time: Cardinal);
var
  Pt: TPickerPoint;
  I: Integer;
  B: TBitmapButton;
begin
  if (HoverTimer = 0) or (HoverTimer <> Id) then Exit;
  if not WizardForm.Active or (WizardForm.ActiveControl = WizardForm.TasksList) then begin
    CloseFlags(nil);
    Exit;
  end;
  if PickerCursor(Pt) and PickerToClient(FlagMenu.Handle, Pt) then
    for I := 0 to LanguageCount-1 do begin
      B := Choices[I].Tile;
      if (Pt.X >= B.Left) and (Pt.X < B.Left+B.Width) and
         (Pt.Y >= B.Top) and (Pt.Y < B.Top+B.Height) then begin
        SetHotChoice(I);
        Exit;
      end;
    end;
  SetHotChoice(-1);
end;

procedure ToggleFlags(Sender: TObject);
begin
  if FlagMenu.Visible then begin
    CloseFlags(nil);
    Exit;
  end;
  if FlagButton.CanFocus then WizardForm.ActiveControl := FlagButton;
  ClickAway.Show;
  FlagMenu.Show;
  if WizardForm.Visible then
    HoverTimer := PickerSetTimer(0, 0, 50, HoverProc);
end;

procedure RefreshLanguagePage;
var
  I: Integer;
begin
  ViewerSelectedCode := Choices[CurrentChoice].Code;
  FlagButton.Caption := Choices[CurrentChoice].Title;
  PaintFace(FlagButton.Bitmap, FlagButton.Width, FlagButton.Height, 10, PaleBlue, LineColor, True, False);
  PaintFlag(FlagButton.Bitmap, CurrentChoice, ScaleX(9), ScaleX(24));
  FlagButton.Invalidate;
  for I := 0 to LanguageCount-1 do DrawLanguage(I);
  WizardForm.Caption := Choices[CurrentChoice].WindowTitle;
  WizardForm.PageNameLabel.Caption := Choices[CurrentChoice].Heading;
  WizardForm.PageDescriptionLabel.Caption := Choices[CurrentChoice].Detail;
  if WizardForm.TasksList.Items.Count > 0 then
    WizardForm.TasksList.ItemCaption[0] := Choices[CurrentChoice].Shortcut;
  WizardForm.NextButton.Caption := Choices[CurrentChoice].ForwardText;
  WizardForm.CancelButton.Caption := Choices[CurrentChoice].CancelText;
end;

procedure ChooseFlag(Sender: TObject);
begin
  if FlagButton.CanFocus then WizardForm.ActiveControl := FlagButton;
  CloseFlags(nil);
  CurrentChoice := TBitmapButton(Sender).Tag;
  ViewerLanguageChosen := True;
  RefreshLanguagePage;
end;

procedure CreateFlagButtons;
var
  Png: TPngImage;
  I, Pad, RowHeight: Integer;
  Page: TNewNotebookPage;
  B: TBitmapButton;
begin
  ExtractTemporaryFile('LanguageFlags.png');
  Png := TPngImage.Create;
  try
    Png.LoadFromFile(ExpandConstant('{tmp}\LanguageFlags.png'));
    FlagStrip := TBitmap.Create;
    FlagStrip.Assign(Png);
  finally
    Png.Free;
  end;
  WizardForm.SelectTasksLabel.Visible := False;
  HotChoice := -1;
  HoverProc := CreateCallback(@MenuHover);
  Page := WizardForm.SelectTasksPage;
  // Keep the list within the page even with larger Windows dialog fonts.
  Pad := ScaleX(6);
  RowHeight := (Page.ClientHeight-ScaleY(60)) div LanguageCount;
  if RowHeight > ScaleY(40) then RowHeight := ScaleY(40);
  ClickAway := TPanel.Create(WizardForm);
  ClickAway.Visible := False;
  ClickAway.Parent := Page;
  ClickAway.BevelOuter := bvNone;
  ClickAway.SetBounds(0, 0, Page.ClientWidth, Page.ClientHeight);
  ClickAway.Color := clWhite;
  ClickAway.OnClick := @CloseFlags;
  ClickAway.SendToBack;

  FlagButton := TBitmapButton.Create(WizardForm);
  FlagButton.Parent := Page;
  FlagButton.AutoSize := False;
  FlagButton.SetBounds(0, ScaleY(8), ScaleX(59), ScaleY(28));
  FlagButton.Cursor := crHand;
  FlagButton.TabStop := True;
  FlagButton.TabOrder := 0;
  FlagButton.OnClick := @ToggleFlags;
  WizardForm.TasksList.SetBounds(ScaleX(77), FlagButton.Top+ScaleY(4),
    Page.ClientWidth-ScaleX(77), ScaleY(24));

  FlagMenu := TPanel.Create(WizardForm);
  FlagMenu.Visible := False;
  FlagMenu.Parent := Page;
  FlagMenu.BevelOuter := bvNone;
  FlagMenu.Color := clWhite;
  FlagMenu.SetBounds(FlagButton.Left, FlagButton.Top+FlagButton.Height+ScaleY(5),
    ScaleX(190), RowHeight*LanguageCount+ScaleY(12));
  FlagMenu.TabOrder := 1;
  MenuFrame := TBitmapImage.Create(WizardForm);
  MenuFrame.Parent := FlagMenu;
  MenuFrame.AutoSize := False;
  MenuFrame.SetBounds(0, 0, FlagMenu.Width, FlagMenu.Height);
  PaintFace(MenuFrame.Bitmap, FlagMenu.Width, FlagMenu.Height, 13, clWhite, LineColor, False, False);
  for I := 0 to LanguageCount-1 do begin
    B := TBitmapButton.Create(WizardForm);
    B.Parent := FlagMenu;
    B.AutoSize := False;
    B.SetBounds(Pad, ScaleY(7)+I*RowHeight, FlagMenu.Width-2*Pad, RowHeight-ScaleY(2));
    B.Caption := Choices[I].Title;
    B.Tag := I;
    B.Cursor := crHand;
    B.TabStop := True;
    B.TabOrder := I;
    B.OnClick := @ChooseFlag;
    Choices[I].Tile := B;
  end;
end;

procedure InitializeWizard;
var
  I: Integer;
  Saved: AnsiString;
begin
  if WizardSilent then Exit;
  LoadViewerChoices;
  for I := 0 to LanguageCount-1 do
    if ActiveLanguage = Choices[I].Id then CurrentChoice := I;
  if (ExpandConstant('{param:LANG|}') = '') then
    if LoadStringFromFile(ViewerPreference(ExpandConstant('{localappdata}')), Saved) then
      for I := 0 to LanguageCount-1 do
        if Trim(String(Saved)) = Choices[I].Code then CurrentChoice := I;
  CreateFlagButtons;
end;

procedure CurPageChanged(CurPageID: Integer);
var
  Lang: TViewerChoice;
begin
  if WizardSilent then Exit;
  CloseFlags(nil);
  Lang := Choices[CurrentChoice];
  WizardForm.Caption := Lang.WindowTitle;
  WizardForm.CancelButton.Caption := Lang.CancelText;
  WizardForm.BackButton.Caption := Lang.BackText;
  case CurPageID of
    wpSelectTasks: RefreshLanguagePage;
    wpReady: begin
      WizardForm.PageNameLabel.Caption := Lang.Ready;
      WizardForm.PageDescriptionLabel.Caption := Lang.ReadyDetail;
      WizardForm.ReadyLabel.Caption := Lang.ReadyHint;
      WizardForm.NextButton.Caption := Lang.InstallText;
    end;
    wpInstalling: begin
      WizardForm.PageNameLabel.Caption := Lang.ProgressText;
      WizardForm.PageDescriptionLabel.Caption := Lang.WaitText;
      // Inno changes its native status text for each operation. Show the
      // file name and the native progress gauge under the localised header.
      if Lang.Id <> ActiveLanguage then WizardForm.StatusLabel.Visible := False;
    end;
    wpFinished: begin
      // Keep Inno's reboot instructions if Windows needs a restart.
      if not WizardForm.YesRadio.Visible and not WizardForm.NoRadio.Visible then begin
        WizardForm.FinishedHeadingLabel.Caption := Lang.Done;
        WizardForm.FinishedLabel.Caption := Lang.DoneDetail;
      end;
      if WizardForm.RunList.Items.Count > 0 then
        WizardForm.RunList.ItemCaption[0] := Lang.Launch;
      WizardForm.NextButton.Caption := Lang.FinishText;
    end;
  end;
end;

function UpdateReadyMemo(Space, NewLine, MemoUserInfoInfo, MemoDirInfo,
  MemoTypeInfo, MemoComponentsInfo, MemoGroupInfo, MemoTasksInfo: String): String;
begin
  if WizardSilent then begin
    Result := MemoDirInfo + NewLine + MemoTasksInfo;
    Exit;
  end;
  Result := Choices[CurrentChoice].Title + NewLine + WizardDirValue;
  if WizardIsTaskSelected('desktopicon') then
    Result := Result + NewLine + Choices[CurrentChoice].Shortcut;
end;

procedure CancelButtonClick(CurPageID: Integer; var Cancel, Confirm: Boolean);
begin
  if not WizardSilent and (CurPageID = wpSelectTasks) and FlagMenu.Visible then begin
    CloseFlags(nil);
    Confirm := False;
    Cancel := False;
    Exit;
  end;
  if not WizardSilent and Confirm and (Choices[CurrentChoice].Id <> ActiveLanguage) then begin
    Confirm := False;
    Cancel := SuppressibleMsgBox(Choices[CurrentChoice].CancelQuestion,
      mbConfirmation, MB_YESNO or MB_DEFBUTTON2, IDNO) = IDYES;
  end;
end;

procedure DeinitializeSetup;
begin
  if HoverTimer <> 0 then PickerKillTimer(0, HoverTimer);
  if FlagStrip <> nil then FlagStrip.Free;
end;
