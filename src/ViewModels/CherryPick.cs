using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.IO;
using System.Text;
using System.Threading.Tasks;

namespace SourceGit.ViewModels
{
    public class CherryPick : Popup
    {
        public List<Models.Commit> Targets
        {
            get;
            private set;
        }

        public bool IsMergeCommit
        {
            get;
            private set;
        }

        public List<Models.Commit> ParentsForMergeCommit
        {
            get;
            private set;
        }

        public int MainlineForMergeCommit
        {
            get;
            set;
        }

        public bool AppendSourceToMessage
        {
            get;
            set;
        }

        public bool AutoCommit
        {
            get;
            set;
        }

        public bool CreateNewBranch
        {
            get => _createNewBranch;
            set
            {
                if (SetProperty(ref _createNewBranch, value))
                    ValidateProperty(_newBranchName, nameof(NewBranchName));
            }
        }

        [CustomValidation(typeof(CherryPick), nameof(ValidateNewBranchName))]
        public string NewBranchName
        {
            get => _newBranchName;
            set => SetProperty(ref _newBranchName, value, true);
        }

        public CherryPick(Repository repo, List<Models.Commit> targets)
        {
            _repo = repo;
            Targets = targets;
            IsMergeCommit = false;
            ParentsForMergeCommit = [];
            MainlineForMergeCommit = 0;
            AppendSourceToMessage = true;
            AutoCommit = true;
            _newBranchName = MakeDefaultNewBranchName();
        }

        public CherryPick(Repository repo, Models.Commit merge, List<Models.Commit> parents)
        {
            _repo = repo;
            Targets = [merge];
            IsMergeCommit = true;
            ParentsForMergeCommit = parents;
            MainlineForMergeCommit = 0;
            AppendSourceToMessage = true;
            AutoCommit = true;
            _newBranchName = MakeDefaultNewBranchName();
        }

        public static ValidationResult ValidateNewBranchName(string name, ValidationContext ctx)
        {
            if (ctx.ObjectInstance is not CherryPick picker)
                return new ValidationResult("Missing runtime context to cherry-pick!");

            if (!picker._createNewBranch)
                return ValidationResult.Success;

            if (!Models.RefName.IsValidBranchName(name))
                return new ValidationResult("Bad branch name format!");

            foreach (var b in picker._repo.Branches)
            {
                if (b.IsLocal && b.Name.Equals(name, StringComparison.Ordinal))
                    return new ValidationResult("A branch with same name already exists!");
            }

            return ValidationResult.Success;
        }

        public override async Task<bool> Sure()
        {
            using var lockWatcher = _repo.LockWatcher();
            _repo.ClearCommitMessage();
            ProgressDescription = "Cherry-Pick commit(s) ...";

            var log = _repo.CreateLog("Cherry-Pick");
            Use(log);

            if (_createNewBranch)
            {
                var current = _repo.CurrentBranch;
                var created = await new Commands.Checkout(_repo.FullPath)
                    .Use(log)
                    .BranchAsync(_newBranchName, "HEAD", false, false);

                if (!created)
                {
                    log.Complete();
                    _repo.MarkWorkingCopyDirtyManually();
                    return false;
                }

                _repo.RefreshAfterCreateBranch(new Models.Branch()
                {
                    Name = _newBranchName,
                    FullName = $"refs/heads/{_newBranchName}",
                    CommitterDate = current?.CommitterDate ?? 0,
                    Head = current?.Head ?? string.Empty,
                    IsLocal = true,
                    Upstream = string.Empty,
                }, true);
            }

            if (IsMergeCommit)
            {
                await new Commands.CherryPick(
                    _repo.FullPath,
                    Targets[0].SHA,
                    !AutoCommit,
                    AppendSourceToMessage,
                    $"-m {MainlineForMergeCommit + 1}")
                    .Use(log)
                    .ExecAsync();
            }
            else
            {
                await new Commands.CherryPick(
                    _repo.FullPath,
                    string.Join(' ', Targets.ConvertAll(c => c.SHA)),
                    !AutoCommit,
                    AppendSourceToMessage,
                    string.Empty)
                    .Use(log)
                    .ExecAsync();

                if (!AutoCommit && Targets.Count > 1)
                {
                    var builder = new StringBuilder();
                    foreach (var t in Targets)
                        builder.Append(t.Subject).Append("\n");

                    builder.Append("\n");
                    foreach (var t in Targets)
                        builder.Append("(cherry picked from commit ").Append(t.SHA).Append(")\n");

                    File.WriteAllText(Path.Combine(_repo.GitDir, "MERGE_MSG"), builder.ToString());
                }
            }

            log.Complete();
            return true;
        }

        private string MakeDefaultNewBranchName()
        {
            var sha = Targets[0].SHA;
            var name = $"cherry-pick/{(sha.Length > 10 ? sha.Substring(0, 10) : sha)}";

            var current = _repo.CurrentBranch;
            if (current is { IsLocal: true, IsDetachedHead: false })
                name = $"{name}-to-{current.Name}";

            return name;
        }

        private readonly Repository _repo = null;
        private bool _createNewBranch = false;
        private string _newBranchName = string.Empty;
    }
}
