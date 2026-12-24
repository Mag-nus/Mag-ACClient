using System;

using ACE.Entity.Enum;

namespace Mag_ACClient.UI
{
    // retail: CChessLogic (gmMiniGameUI.c), a move it refuses is never sent
    public sealed partial class HudChessState
    {
        // the square a pawn passed over on the last move
        private (int X, int Y)? enPassantSite;

        private ChessMoveResult TryMove(int fromX, int fromY, int toX, int toY)
        {
            var piece = board[fromX, fromY];
            if (piece.Kind == HudChessPieceKind.None)
                return ChessMoveResult.BadMoveNoPiece;
            if (piece.Team != Team)
                return ChessMoveResult.BadMoveNotYours;

            var result = piece.Kind == HudChessPieceKind.King && fromY == toY && Math.Abs(toX - fromX) == 2
                ? TestCastling(fromX, fromY, toX)
                : TestMoveAndSelfCheck(fromX, fromY, toX, toY);
            if (result <= 0)
                return result;

            if (piece.Kind == HudChessPieceKind.Pawn && (toY == 0 || toY == 7))
                result |= ChessMoveResult.OKMovePromotion;
            ApplyMoveInternal(fromX, fromY, toX, toY);
            return result | CheckResult(1 - piece.Team);
        }

        private ChessMoveResult CheckResult(int team)
        {
            if (!IsInCheck(team))
                return ChessMoveResult.NoMoveResult;
            return HasLegalMove(team) ? ChessMoveResult.OKMoveCheck : ChessMoveResult.OKMoveCheckmate;
        }

        private ChessMoveResult TestCanGetThere(int fromX, int fromY, int toX, int toY, bool enPassant)
        {
            if (!IsValidSquare(toX, toY))
                return ChessMoveResult.BadMoveDestination;

            var piece = board[fromX, fromY];
            var dx = toX - fromX;
            var dy = piece.Team == 0 ? toY - fromY : fromY - toY;
            var target = board[toX, toY];
            ChessMoveResult result;
            if (enPassant && piece.Kind == HudChessPieceKind.Pawn && enPassantSite == (toX, toY) && CanAttack(piece, dx, dy))
                result = ChessMoveResult.OKMoveToEmptySquare | ChessMoveResult.OKMoveToOccupiedSquare;
            else if (target.Kind != HudChessPieceKind.None)
            {
                if (target.Team == piece.Team)
                    return ChessMoveResult.BadMoveWouldClobber;
                if (!CanAttack(piece, dx, dy))
                    return ChessMoveResult.BadMoveDirection;
                result = ChessMoveResult.OKMoveToOccupiedSquare;
            }
            else
            {
                if (!CanGoTo(piece, dx, dy))
                    return ChessMoveResult.BadMoveDirection;
                result = ChessMoveResult.OKMoveToEmptySquare;
            }

            if (piece.Kind == HudChessPieceKind.Knight)
                return result;

            var steps = Math.Max(Math.Abs(dx), Math.Abs(dy));
            for (var i = 1; i < steps; i++)
                if (board[fromX + Math.Sign(dx) * i, fromY + Math.Sign(toY - fromY) * i].Kind != HudChessPieceKind.None)
                    return ChessMoveResult.BadMoveWouldCollide;
            return result;
        }

        private static bool CanGoTo(HudChessPiece piece, int dx, int dy) => piece.Kind switch
        {
            HudChessPieceKind.Pawn => dx == 0 && (dy == 1 || (dy == 2 && !piece.HasMoved)),
            HudChessPieceKind.Rook => (dx == 0) != (dy == 0),
            HudChessPieceKind.Knight => Math.Abs(dx * dy) == 2,
            HudChessPieceKind.Bishop => Math.Abs(dx) == Math.Abs(dy),
            HudChessPieceKind.Queen => dx == 0 || dy == 0 || Math.Abs(dx) == Math.Abs(dy),
            HudChessPieceKind.King => Math.Abs(dx) < 2 && Math.Abs(dy) < 2,
            _ => false
        };

        private static bool CanAttack(HudChessPiece piece, int dx, int dy) =>
            piece.Kind == HudChessPieceKind.Pawn ? Math.Abs(dx) == 1 && dy == 1 : CanGoTo(piece, dx, dy);

        private ChessMoveResult TestMoveAndSelfCheck(int fromX, int fromY, int toX, int toY)
        {
            var result = TestCanGetThere(fromX, fromY, toX, toY, enPassant: true);
            return result > 0 && MovesIntoCheck(fromX, fromY, toX, toY) ? ChessMoveResult.BadMoveSelfCheck : result;
        }

        private bool MovesIntoCheck(int fromX, int fromY, int toX, int toY)
        {
            var saved = (HudChessPiece[,])board.Clone();
            var site = enPassantSite;
            var team = board[fromX, fromY].Team;
            ApplyMoveInternal(fromX, fromY, toX, toY);
            var check = IsInCheck(team);
            Array.Copy(saved, board, board.Length);
            enPassantSite = site;
            return check;
        }

        private bool IsInCheck(int team)
        {
            for (var kingX = 0; kingX < 8; kingX++)
                for (var kingY = 0; kingY < 8; kingY++)
                {
                    if (board[kingX, kingY].Kind != HudChessPieceKind.King || board[kingX, kingY].Team != team)
                        continue;
                    for (var x = 0; x < 8; x++)
                        for (var y = 0; y < 8; y++)
                            if (board[x, y].Kind != HudChessPieceKind.None && board[x, y].Team != team
                                && TestCanGetThere(x, y, kingX, kingY, enPassant: false) > 0)
                                return true;
                    return false;
                }
            return false;
        }

        // retail's mate test misses an en passant capture of the checking pawn (docs/RETAIL-BUGS.md)
        private bool HasLegalMove(int team)
        {
            for (var x = 0; x < 8; x++)
                for (var y = 0; y < 8; y++)
                {
                    if (board[x, y].Kind == HudChessPieceKind.None || board[x, y].Team != team)
                        continue;
                    for (var toX = 0; toX < 8; toX++)
                        for (var toY = 0; toY < 8; toY++)
                            if (TestMoveAndSelfCheck(x, y, toX, toY) > 0)
                                return true;
                }
            return false;
        }

        private ChessMoveResult TestCastling(int kingX, int y, int toX)
        {
            var king = board[kingX, y];
            if (IsInCheck(king.Team))
                return ChessMoveResult.BadMoveCantCastleOutOfCheck;
            if (king.HasMoved)
                return ChessMoveResult.BadMoveCantCastleAfterMoving;

            var dir = toX < kingX ? -1 : 1;
            for (var x = kingX + dir; x >= 0 && x < 8; x += dir)
            {
                var piece = board[x, y];
                if (piece.Kind == HudChessPieceKind.None)
                    continue;
                if (piece.Kind != HudChessPieceKind.Rook || piece.Team != king.Team)
                    return ChessMoveResult.BadMoveWouldCollide;
                if (piece.HasMoved)
                    return ChessMoveResult.BadMoveCantCastleAfterMoving;
                if (MovesIntoCheck(kingX, y, kingX + dir, y))
                    return ChessMoveResult.BadMoveCantCastleThroughCheck;
                return MovesIntoCheck(kingX, y, toX, y) ? ChessMoveResult.BadMoveSelfCheck : ChessMoveResult.OKMoveToEmptySquare;
            }
            return ChessMoveResult.BadMoveNoPiece;
        }
    }
}
