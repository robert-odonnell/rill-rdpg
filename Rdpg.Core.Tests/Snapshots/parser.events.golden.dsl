section Tokens
  token 0 A
  token 1 B

section Names
  rule 0 Start
  rule 1 Item
  rule 2 __syn_Start_opt_0

section TokenSets
  set 0 = [0, 1]
  set 1 = [0, 1]

section SplitPolicies
  <none>

section Guards
  guard-rule 0
    prod 0 symbols=[NonTerminal:1, NonTerminal:2]
  guard-rule 1
    prod 0 symbols=[Terminal:0]
    prod 1 symbols=[Terminal:1]
  guard-rule 2
    prod 0 symbols=[NonTerminal:1]
    prod 1 symbols=[Epsilon:-1]

section Decisions
  decision-fn rule=1 plan=0
  plan 0 IfChain1 lookahead=Lookahead1 default=-1 coverage=-1 ordered=[0, 1] gates=[]
    entry token=0 -> prod=0
    entry token=1 -> prod=1

section Recovery
  rule=1 follow=1 sync=1 expected=1

section Pratt

section Units
  function kind=LLRule rule=0 self=GlobalRule:rule=0:scope=-1 decision=none
    begin-node rule=0
    call GlobalRule:rule=1:scope=-1
    optional-expr set=0 call=GlobalRule:rule=1:scope=-1
    end-node rule=0
    return
  function kind=LLRule rule=1 self=GlobalRule:rule=1:scope=-1 decision=0
    begin-node rule=1
    begin-dispatch plan=0 no-match=[sync:1]
    begin-case-region prod=0
    expect token=0
    case-transfer
    end-case-region
    begin-case-region prod=1
    expect token=1
    case-transfer
    end-case-region
    end-dispatch
    end-node rule=1
    return
