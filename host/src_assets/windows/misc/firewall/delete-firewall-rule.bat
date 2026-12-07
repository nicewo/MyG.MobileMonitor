@echo off

set RULE_NAME=MyGMobileMonitor

rem Delete the rule
netsh advfirewall firewall delete rule name=%RULE_NAME%
