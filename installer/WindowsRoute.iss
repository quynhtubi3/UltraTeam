// Setup and the extraction fixture share these exact conditions. Only the
// fixture substitutes version inputs. There is no command-line override.
function ViewerRoute(Major, Minor, Build, SP: Integer; Os64: Boolean): Integer;
begin
  Result := 0;
  if (Major = 6) and (Minor = 1) and (Build >= 7601) and (SP >= 1) then
    Result := 7
  else if (Major = 10) and (Build >= 17763) then
  begin
    if Os64 then Result := 64 else Result := 32;
  end;
end;

function CurrentRoute(): Integer;
var
  V: TWindowsVersion;
begin
  GetWindowsVersionEx(V);
  Result := ViewerRoute(V.Major, V.Minor, V.Build, V.ServicePackMajor, IsWin64);
end;

function Windows7(): Boolean;
begin
  Result := CurrentRoute = 7;
end;

function ModernX86(): Boolean;
begin
  Result := CurrentRoute = 32;
end;

function ModernX64(): Boolean;
begin
  Result := CurrentRoute = 64;
end;
