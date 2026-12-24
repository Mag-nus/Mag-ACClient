using System;

using ACE.Entity.Enum;
using ACE.Networking.Common.Messages.Structures;

namespace Mag_ACClient.UI
{
    public enum HudChessPhase
    {
        Idle = 0,
        Joining = 1,
        WaitingForPlayers = 2,
        MyTurn = 3,
        AwaitingMoveResponse = 4,
        OpponentTurn = 5
    }

    public enum HudChessPieceKind
    {
        None = 0,
        Pawn = 1,
        Rook = 2,
        Knight = 3,
        Bishop = 4,
        Queen = 5,
        King = 6
    }

    public readonly record struct HudChessPiece(int Team, HudChessPieceKind Kind, bool HasMoved);

    /// <summary>
    /// Retail <c>gmMiniGameUI</c> / <c>GameBoardGrid</c> Chess board state machine (gmMiniGameUI.c).
    /// Manages the 8x8 board, team orientation, optimistic moves with rollback on server rejection,
    /// castling/en-passant/promotion, stalemate offers, and retail status messages.
    /// </summary>
    public sealed partial class HudChessState
    {
        // Retail piece icons from LayoutDesc 0x2100001F property 0x10000021 (gmMiniGameUI.c:1190-1201).
        public const uint IconWhitePawn = 0x06004CFDu;
        public const uint IconWhiteBishop = 0x06004CFEu;
        public const uint IconWhiteKnight = 0x06004CFFu;
        public const uint IconWhiteRook = 0x06004D00u;
        public const uint IconWhiteQueen = 0x06004D01u;
        public const uint IconWhiteKing = 0x06004D02u;
        public const uint IconBlackPawn = 0x06004D03u;
        public const uint IconBlackBishop = 0x06004D04u;
        public const uint IconBlackKnight = 0x06004D05u;
        public const uint IconBlackRook = 0x06004D06u;
        public const uint IconBlackQueen = 0x06004D07u;
        public const uint IconBlackKing = 0x06004D08u;

        private const string JoinPrompt = "To join a game, select and use the game board.";

        private readonly HudChessPiece[,] board = new HudChessPiece[8, 8];
        private readonly HudChessPiece[,] previousBoard = new HudChessPiece[8, 8];
        private (int X, int Y)? previousEnPassantSite;
        private bool hasPreviousSnapshot;

        // outlives Team, so that the last position stays the way it was seen
        private int boardSide;

        public uint BoardId { get; private set; }
        public int Team { get; private set; } = -1;
        public HudChessPhase Phase { get; private set; } = HudChessPhase.Idle;
        public bool IsActive => BoardId != 0 && Phase != HudChessPhase.Idle;
        public bool StalemateOffered { get; private set; }
        public bool OpponentOfferedStalemate { get; private set; }
        public string StatusText { get; private set; } = JoinPrompt;
        public (int X, int Y)? SelectedSquare { get; private set; }

        public HudChessPiece GetPiece(int x, int y) =>
            IsValidSquare(x, y) ? board[x, y] : default;

        public static bool IsValidSquare(int x, int y) => x >= 0 && x < 8 && y >= 0 && y < 8;

        public static uint GetPieceIconId(HudChessPiece piece)
        {
            if (piece.Kind == HudChessPieceKind.None)
                return 0u;
            var black = piece.Team != 0;
            return piece.Kind switch
            {
                HudChessPieceKind.Pawn => black ? IconBlackPawn : IconWhitePawn,
                HudChessPieceKind.Bishop => black ? IconBlackBishop : IconWhiteBishop,
                HudChessPieceKind.Knight => black ? IconBlackKnight : IconWhiteKnight,
                HudChessPieceKind.Rook => black ? IconBlackRook : IconWhiteRook,
                HudChessPieceKind.Queen => black ? IconBlackQueen : IconWhiteQueen,
                HudChessPieceKind.King => black ? IconBlackKing : IconWhiteKing,
                _ => 0u
            };
        }

        /// <summary>
        /// Converts a visual 8x8 screen grid cell (col 0..7 left-to-right, row 0..7 top-to-bottom)
        /// into board coordinates matching retail <c>GameBoardGrid::HandleMousePresses</c> (gmMiniGameUI.c:2620-2625).
        /// White (team 0) sees White at bottom; Black (team 1) sees Black at bottom.
        /// </summary>
        public (int X, int Y) ScreenToBoard(int col, int row) =>
            boardSide == 1 ? (7 - col, row) : (col, 7 - row);

        public (int Col, int Row) BoardToScreen(int x, int y) =>
            boardSide == 1 ? (7 - x, y) : (x, 7 - y);

        public string BeginJoin(uint boardId)
        {
            if (boardId == 0)
                return null;
            if (BoardId == boardId && Phase != HudChessPhase.Idle)
                return "You are already playing this game.";
            if (BoardId != 0 && Phase != HudChessPhase.Idle)
                return "You are already playing another game.";

            BoardId = boardId;
            Team = -1;
            Phase = HudChessPhase.Joining;
            StalemateOffered = false;
            OpponentOfferedStalemate = false;
            SelectedSquare = null;
            hasPreviousSnapshot = false;
            StatusText = "Attempting to join game, please wait...";
            return null;
        }

        public string HandleJoinResponse(uint boardId, ChessColor color)
        {
            if (boardId != BoardId || Phase != HudChessPhase.Joining)
                return null;

            if ((int)color < 0)
            {
                BoardId = 0;
                Team = -1;
                Phase = HudChessPhase.Idle;
                StatusText = "You could not join that game.";
                return StatusText;
            }

            Team = boardSide = (int)color;
            Phase = HudChessPhase.WaitingForPlayers;
            StalemateOffered = false;
            OpponentOfferedStalemate = false;
            ResetBoard();
            StatusText = "You have joined the game, waiting for all players to be ready.";
            return StatusText;
        }

        public string HandleStartGame(uint boardId, ChessColor firstTurn)
        {
            if (boardId != BoardId || Phase != HudChessPhase.WaitingForPlayers)
                return null;

            if ((int)firstTurn == Team)
            {
                Phase = HudChessPhase.MyTurn;
                StatusText = "The game has begun, it is your turn to move.";
            }
            else
            {
                Phase = HudChessPhase.OpponentTurn;
                StatusText = "The game has begun, waiting for your opponent to move.";
            }
            return StatusText;
        }

        /// <summary>
        /// Handles clicking board square (<paramref name="boardX"/>, <paramref name="boardY"/>).
        /// Returns the (FromX, FromY, ToX, ToY) coordinates to transmit via <c>GameActionChessMove</c> when a move is issued,
        /// and the chat line retail prints for it or for a refused move.
        /// </summary>
        public (int FromX, int FromY, int ToX, int ToY)? ClickSquare(int boardX, int boardY, out string message)
        {
            message = null;
            if (Phase != HudChessPhase.MyTurn || !IsValidSquare(boardX, boardY))
                return null;

            if (SelectedSquare is var (sx, sy))
            {
                if (sx == boardX && sy == boardY)
                {
                    SelectedSquare = null;
                    return null;
                }

                SnapshotBoard();
                var result = TryMove(sx, sy, boardX, boardY);
                if (result <= 0)
                {
                    SelectedSquare = null;
                    StatusText = message = FormatMoveError((int)result);
                    return null;
                }

                // retail: the frame stays on the moved piece until the server answers
                SelectedSquare = (boardX, boardY);
                Phase = HudChessPhase.AwaitingMoveResponse;
                if ((result & ChessMoveResult.OKMoveCheckmate) != 0)
                    message = "You have checkmated your opponent!";
                else if ((result & ChessMoveResult.OKMoveCheck) != 0)
                    message = "Move in progress.  Your opponent is in Check.";
                else
                    message = "Move in progress.";
                StatusText = message;
                return (sx, sy, boardX, boardY);
            }

            var clicked = board[boardX, boardY];
            if (clicked.Kind != HudChessPieceKind.None && clicked.Team == Team)
                SelectedSquare = (boardX, boardY);
            return null;
        }

        public string HandleMoveResponse(uint boardId, ChessMoveResult result)
        {
            if (boardId != BoardId || Phase != HudChessPhase.AwaitingMoveResponse)
                return null;

            var code = (int)result;
            if (code <= 0)
            {
                RestoreSnapshot();
                Phase = HudChessPhase.MyTurn;
                StatusText = FormatMoveError(code);
                return StatusText;
            }

            hasPreviousSnapshot = false;
            SelectedSquare = null;
            Phase = HudChessPhase.OpponentTurn;
            StatusText = "Waiting for your opponent to move.";
            return StatusText;
        }

        public string HandleOpponentTurn(uint boardId, ChessColor team, GameMoveData move)
        {
            if (boardId != BoardId || Phase != HudChessPhase.OpponentTurn)
                return null;

            Phase = HudChessPhase.MyTurn;
            SelectedSquare = null;
            StatusText = "It is your turn to move.";
            if (move.Type == ChessMoveType.FromTo)
            {
                ApplyMoveInternal(move.FromX, move.FromY, move.ToX, move.ToY);
                var check = CheckResult(Team);
                if (check == ChessMoveResult.OKMoveCheckmate)
                    StatusText = "You have been checkmated!";
                else if (check == ChessMoveResult.OKMoveCheck)
                    StatusText = "You are in check!  It is your turn to move.";
            }
            else if (move.Type == ChessMoveType.Pass)
            {
                enPassantSite = null;
                StatusText = "Your opponent passed. It is your turn to move.";
            }
            return StatusText;
        }

        public string HandleOpponentStalemate(uint boardId, bool offered)
        {
            if (boardId != BoardId)
                return null;

            OpponentOfferedStalemate = offered;
            StatusText = offered
                ? "Your opponent has declared a stalemate.  To agree, press your stalemate button."
                : "Your opponent has retracted their offer of stalemate.";
            return StatusText;
        }

        public string HandleGameOver(uint boardId, int winner)
        {
            if (boardId != BoardId)
                return null;

            // retail: an aborted game ends without a line
            if (winner == -2)
            {
                ResetToIdle();
                return null;
            }

            string msg;
            if (winner == -1)
                msg = "The game has ended in a stalemate.";
            else if (winner == Team)
                msg = "You are victorious!";
            else
                msg = "You have been defeated!";

            ResetToIdle(msg + "  " + JoinPrompt);
            return StatusText;
        }

        public bool ToggleStalemateOffer()
        {
            if (!IsActive)
                return false;

            StalemateOffered = !StalemateOffered;
            return StalemateOffered;
        }

        public string Resign()
        {
            ResetToIdle();
            return StatusText;
        }

        public void ResetToIdle(string message = null)
        {
            BoardId = 0;
            Team = -1;
            Phase = HudChessPhase.Idle;
            StalemateOffered = false;
            OpponentOfferedStalemate = false;
            SelectedSquare = null;
            hasPreviousSnapshot = false;
            StatusText = message ?? JoinPrompt;
        }

        public void ResetBoard()
        {
            Array.Clear(board);
            Array.Clear(previousBoard);
            hasPreviousSnapshot = false;
            SelectedSquare = null;
            enPassantSite = null;

            // Retail GameBoardGrid::Reset (gmMiniGameUI.c:1524-1665): White (team 0) on ranks y=0..1, Black (team 1) on y=6..7.
            HudChessPieceKind[] backRank =
            {
                HudChessPieceKind.Rook,
                HudChessPieceKind.Knight,
                HudChessPieceKind.Bishop,
                HudChessPieceKind.Queen,
                HudChessPieceKind.King,
                HudChessPieceKind.Bishop,
                HudChessPieceKind.Knight,
                HudChessPieceKind.Rook
            };
            for (var x = 0; x < 8; x++)
            {
                board[x, 0] = new HudChessPiece(0, backRank[x], HasMoved: false);
                board[x, 1] = new HudChessPiece(0, HudChessPieceKind.Pawn, HasMoved: false);
                board[x, 6] = new HudChessPiece(1, HudChessPieceKind.Pawn, HasMoved: false);
                board[x, 7] = new HudChessPiece(1, backRank[x], HasMoved: false);
            }
        }

        public static string FormatMoveError(int code)
        {
            if (code == -3)
                return "Its not your turn, please wait for your opponents move.";

            var reason = code switch
            {
                -100 => "The selected piece cannot move that direction",
                -101 => "The selected piece cannot move that far",
                -102 => "You tried to move an empty square",
                -103 => "The selected piece is not yours",
                -104 => "You cannot move off the board",
                -105 => "You cannot attack your own pieces",
                -106 => "That move would put you in check",
                -107 => "You can only move through empty squares",
                -108 => "You cannot castle out of check",
                -109 => "You cannot castle through check",
                -110 => "You cannot castle after moving the King or Rook",
                _ => "That move is invalid"
            };
            return reason + ", try again.  It is your turn to move.";
        }

        private void SnapshotBoard()
        {
            Array.Copy(board, previousBoard, board.Length);
            previousEnPassantSite = enPassantSite;
            hasPreviousSnapshot = true;
        }

        private void RestoreSnapshot()
        {
            if (hasPreviousSnapshot)
            {
                Array.Copy(previousBoard, board, board.Length);
                enPassantSite = previousEnPassantSite;
            }
            hasPreviousSnapshot = false;
        }

        private void ApplyMoveInternal(int fromX, int fromY, int toX, int toY)
        {
            if (!IsValidSquare(fromX, fromY) || !IsValidSquare(toX, toY))
                return;

            var moving = board[fromX, fromY];
            if (moving.Kind == HudChessPieceKind.None)
                return;

            enPassantSite = moving.Kind == HudChessPieceKind.Pawn && Math.Abs(toY - fromY) == 2
                ? (fromX, (fromY + toY) / 2)
                : null;

            // Castling: King moves exactly 2 squares horizontally on its back rank.
            if (moving.Kind == HudChessPieceKind.King && fromY == toY && Math.Abs(toX - fromX) == 2)
            {
                var dir = toX > fromX ? 1 : -1;
                var rookX = dir > 0 ? 7 : 0;
                var kingDestX = fromX + 2 * dir;
                var rookDestX = fromX + dir;
                var rook = board[rookX, fromY];
                board[fromX, fromY] = default;
                board[kingDestX, fromY] = moving with { HasMoved = true };
                if (rook.Kind == HudChessPieceKind.Rook && rook.Team == moving.Team)
                {
                    board[rookX, fromY] = default;
                    board[rookDestX, fromY] = rook with { HasMoved = true };
                }
                return;
            }

            // En passant: Pawn moves diagonally into an empty square, capturing the adjacent pawn.
            if (moving.Kind == HudChessPieceKind.Pawn && fromX != toX && board[toX, toY].Kind == HudChessPieceKind.None)
            {
                var adj = board[toX, fromY];
                if (adj.Kind == HudChessPieceKind.Pawn && adj.Team != moving.Team)
                    board[toX, fromY] = default;
            }

            board[fromX, fromY] = default;
            var promotedKind = moving.Kind == HudChessPieceKind.Pawn && (toY == 0 || toY == 7)
                ? HudChessPieceKind.Queen
                : moving.Kind;
            board[toX, toY] = new HudChessPiece(moving.Team, promotedKind, HasMoved: true);
        }
    }
}
